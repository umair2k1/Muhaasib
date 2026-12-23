using System.Text;
using System.Text.Json;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Platform;
using Serilog.Core;
using Serilog.Events;

namespace Muhaasib.Infrastructure.Observability;

/// <summary>
/// Captures tenant-scoped structured Serilog events into <see cref="IDiagnosticLogQueue"/>
/// with automatic secret + customer PII redaction and strict fault isolation (Invariant 17).
/// </summary>
public sealed class DiagnosticLogSink : ILogEventSink
{
    private static readonly string DefaultBackendVersion =
        typeof(DiagnosticLogSink).Assembly.GetName().Version?.ToString() ?? "1.0.0";

    private static readonly HashSet<string> PromotedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "CorrelationId",
        "OperationId",
        "UserId",
        "DeviceId",
        "TenantId",
        "AppVersion",
        "BackendVersion",
        "Module",
        "Action",
        "Endpoint",
        "Method",
        "StatusCode",
        "ErrorCode",
        "SyncState",
        "RetryCount"
    };

    private readonly IDiagnosticLogQueue _queue;
    private readonly string _backendVersion;

    public DiagnosticLogSink(IDiagnosticLogQueue queue, string? backendVersion = null)
    {
        _queue = queue;
        _backendVersion = string.IsNullOrWhiteSpace(backendVersion) ? DefaultBackendVersion : backendVersion;
    }

    public void Emit(LogEvent logEvent)
    {
        try
        {
            var tenantRaw = GetStringProperty(logEvent, "TenantId");
            if (!Guid.TryParse(tenantRaw, out var tenantId) || tenantId == Guid.Empty)
                return;

            var sourceContext = GetStringProperty(logEvent, "SourceContext");
            var statusCode = GetIntProperty(logEvent, "StatusCode");
            if (logEvent.Level < LogEventLevel.Warning
                && !statusCode.HasValue
                && !string.IsNullOrEmpty(sourceContext)
                && (sourceContext.StartsWith("Microsoft.", StringComparison.Ordinal)
                    || sourceContext.StartsWith("System.", StringComparison.Ordinal)
                    || sourceContext.StartsWith("Hangfire.", StringComparison.Ordinal)))
            {
                return;
            }

            var endpoint = GetStringProperty(logEvent, "Endpoint");
            if (logEvent.Level < LogEventLevel.Warning && !string.IsNullOrEmpty(endpoint))
            {
                if (endpoint.StartsWith("/health", StringComparison.OrdinalIgnoreCase)
                    || endpoint.StartsWith("/api/realtime/events", StringComparison.OrdinalIgnoreCase)
                    || endpoint.StartsWith("/api/diagnostics/logs", StringComparison.OrdinalIgnoreCase)
                    || endpoint.StartsWith("/api/diagnostics/export", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            var message = logEvent.RenderMessage();
            // Client diagnostic reports are already stored canonically in client_diagnostic_reports.
            if (message.StartsWith("Client diagnostic [", StringComparison.Ordinal))
                return;

            var userRaw = GetStringProperty(logEvent, "UserId");
            Guid? userId = Guid.TryParse(userRaw, out var parsedUserId) && parsedUserId != Guid.Empty
                ? parsedUserId
                : null;

            var exceptionSummary = logEvent.Exception is null
                ? null
                : $"{logEvent.Exception.GetType().FullName}: {logEvent.Exception.Message}";
            var stackTrace = logEvent.Exception?.ToString();
            var propertiesJson = BuildPropertiesJson(logEvent);

            var entry = DiagnosticLogEntry.Create(
                tenantId: tenantId,
                occurredAt: logEvent.Timestamp,
                severity: logEvent.Level.ToString(),
                message: message,
                correlationId: GetStringProperty(logEvent, "CorrelationId"),
                operationId: GetStringProperty(logEvent, "OperationId"),
                userId: userId,
                deviceId: GetStringProperty(logEvent, "DeviceId"),
                appVersion: GetStringProperty(logEvent, "AppVersion"),
                backendVersion: GetStringProperty(logEvent, "BackendVersion") ?? _backendVersion,
                module: GetStringProperty(logEvent, "Module"),
                action: GetStringProperty(logEvent, "Action"),
                endpoint: endpoint,
                method: GetStringProperty(logEvent, "Method"),
                statusCode: statusCode,
                errorCode: GetStringProperty(logEvent, "ErrorCode"),
                syncState: GetStringProperty(logEvent, "SyncState"),
                retryCount: GetIntProperty(logEvent, "RetryCount") is { } rc && rc >= 0 ? rc : null,
                exception: exceptionSummary,
                stackTrace: stackTrace,
                propertiesJson: propertiesJson);

            _queue.Enqueue(entry);
        }
        catch
        {
            // Invariant 17: diagnostic log capture failures must never throw or disrupt callers.
        }
    }

    private static string? BuildPropertiesJson(LogEvent logEvent)
    {
        var extras = logEvent.Properties
            .Where(kv => !PromotedKeys.Contains(kv.Key))
            .ToList();
        if (extras.Count == 0)
            return null;

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var kv in extras)
            {
                if (kv.Key.Contains('\0'))
                    continue;
                writer.WritePropertyName(kv.Key);
                if (LogRedactor.IsSensitiveKey(kv.Key) || LogRedactor.IsPiiKey(kv.Key))
                {
                    writer.WriteStringValue(LogRedactor.RedactedValue);
                }
                else
                {
                    WritePropertyValue(writer, kv.Value);
                }
            }
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WritePropertyValue(Utf8JsonWriter writer, LogEventPropertyValue value)
    {
        switch (value)
        {
            case ScalarValue scalar:
                if (scalar.Value is null) writer.WriteNullValue();
                else if (scalar.Value is bool b) writer.WriteBooleanValue(b);
                else if (scalar.Value is int i) writer.WriteNumberValue(i);
                else if (scalar.Value is long l) writer.WriteNumberValue(l);
                else if (scalar.Value is decimal dec) writer.WriteNumberValue(dec);
                else writer.WriteStringValue(LogRedactor.RedactDiagnosticsText(scalar.Value.ToString()));
                break;

            case SequenceValue seq:
                writer.WriteStartArray();
                foreach (var item in seq.Elements)
                    WritePropertyValue(writer, item);
                writer.WriteEndArray();
                break;

            case StructureValue structure:
                writer.WriteStartObject();
                foreach (var p in structure.Properties)
                {
                    writer.WritePropertyName(p.Name);
                    if (LogRedactor.IsSensitiveKey(p.Name) || LogRedactor.IsPiiKey(p.Name))
                        writer.WriteStringValue(LogRedactor.RedactedValue);
                    else
                        WritePropertyValue(writer, p.Value);
                }
                writer.WriteEndObject();
                break;

            case DictionaryValue dict:
                writer.WriteStartObject();
                foreach (var kv in dict.Elements)
                {
                    var key = kv.Key.Value?.ToString() ?? string.Empty;
                    writer.WritePropertyName(key);
                    if (LogRedactor.IsSensitiveKey(key) || LogRedactor.IsPiiKey(key))
                        writer.WriteStringValue(LogRedactor.RedactedValue);
                    else
                        WritePropertyValue(writer, kv.Value);
                }
                writer.WriteEndObject();
                break;

            default:
                writer.WriteStringValue(LogRedactor.RedactDiagnosticsText(value.ToString()));
                break;
        }
    }

    private static string? GetStringProperty(LogEvent logEvent, string name)
    {
        if (!logEvent.Properties.TryGetValue(name, out var prop))
            return null;

        if (prop is ScalarValue scalar)
        {
            if (scalar.Value is null) return null;
            var s = scalar.Value.ToString();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }

        var raw = prop.ToString().Trim('"');
        return string.IsNullOrWhiteSpace(raw) ? null : raw;
    }

    private static int? GetIntProperty(LogEvent logEvent, string name)
    {
        if (!logEvent.Properties.TryGetValue(name, out var prop) || prop is not ScalarValue scalar || scalar.Value is null)
            return null;

        return scalar.Value switch
        {
            int i => i,
            long l => (int)l,
            _ => int.TryParse(scalar.Value.ToString(), out var parsed) ? parsed : null
        };
    }
}
