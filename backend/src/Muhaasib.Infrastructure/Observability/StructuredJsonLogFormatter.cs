using System.Reflection;
using System.Text;
using System.Text.Json;
using Muhaasib.Domain.Platform;
using Serilog.Events;
using Serilog.Formatting;

namespace Muhaasib.Infrastructure.Observability;

/// <summary>
/// Emits single-line structured JSON logs containing all §20.2 fields with automatic secret redaction
/// and fault isolation so a formatting failure never disrupts business execution (Invariant 17).
/// </summary>
public sealed class StructuredJsonLogFormatter : ITextFormatter
{
    private static readonly string DefaultBackendVersion =
        typeof(StructuredJsonLogFormatter).Assembly.GetName().Version?.ToString() ?? "1.0.0";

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

    private readonly string _backendVersion;

    public StructuredJsonLogFormatter(string? backendVersion = null)
    {
        _backendVersion = string.IsNullOrWhiteSpace(backendVersion) ? DefaultBackendVersion : backendVersion;
    }

    public void Format(LogEvent logEvent, TextWriter output)
    {
        try
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();

                writer.WriteString("timestamp", logEvent.Timestamp.ToUniversalTime().ToString("O"));
                writer.WriteString("severity", logEvent.Level.ToString());

                WriteOptionalString(writer, "correlationId", GetStringProperty(logEvent, "CorrelationId"));
                WriteOptionalString(writer, "operationId", GetStringProperty(logEvent, "OperationId"));
                WriteOptionalString(writer, "userId", GetStringProperty(logEvent, "UserId"));
                WriteOptionalString(writer, "deviceId", GetStringProperty(logEvent, "DeviceId"));
                WriteOptionalString(writer, "tenantId", GetStringProperty(logEvent, "TenantId"));
                WriteOptionalString(writer, "appVersion", GetStringProperty(logEvent, "AppVersion"));
                writer.WriteString("backendVersion", GetStringProperty(logEvent, "BackendVersion") ?? _backendVersion);
                WriteOptionalString(writer, "module", GetStringProperty(logEvent, "Module"));
                WriteOptionalString(writer, "action", GetStringProperty(logEvent, "Action"));
                WriteOptionalString(writer, "endpoint", GetStringProperty(logEvent, "Endpoint"));
                WriteOptionalString(writer, "method", GetStringProperty(logEvent, "Method"));
                WriteOptionalInt(writer, "statusCode", GetIntProperty(logEvent, "StatusCode"));
                WriteOptionalString(writer, "errorCode", GetStringProperty(logEvent, "ErrorCode"));
                WriteOptionalString(writer, "syncState", GetStringProperty(logEvent, "SyncState"));
                WriteOptionalInt(writer, "retryCount", GetIntProperty(logEvent, "RetryCount"));

                writer.WriteString("message", LogRedactor.RedactText(logEvent.RenderMessage()));

                if (logEvent.Exception is not null)
                {
                    writer.WriteString("exception", LogRedactor.RedactText($"{logEvent.Exception.GetType().FullName}: {logEvent.Exception.Message}"));
                    WriteOptionalString(writer, "stackTrace", LogRedactor.RedactNullableText(logEvent.Exception.ToString(), 8000));
                }
                else
                {
                    writer.WriteNull("exception");
                    writer.WriteNull("stackTrace");
                }

                var hasExtra = false;
                foreach (var kv in logEvent.Properties)
                {
                    if (PromotedKeys.Contains(kv.Key))
                        continue;

                    if (!hasExtra)
                    {
                        writer.WriteStartObject("properties");
                        hasExtra = true;
                    }

                    writer.WritePropertyName(kv.Key);
                    if (LogRedactor.IsSensitiveKey(kv.Key))
                    {
                        writer.WriteStringValue(LogRedactor.RedactedValue);
                    }
                    else
                    {
                        WritePropertyValue(writer, kv.Value);
                    }
                }

                if (hasExtra)
                {
                    writer.WriteEndObject();
                }

                writer.WriteEndObject();
            }

            output.WriteLine(Encoding.UTF8.GetString(stream.ToArray()));
        }
        catch
        {
            // Invariant 17: logging failures must never propagate or block business operations.
            try
            {
                output.WriteLine("{\"severity\":\"Warning\",\"message\":\"Structured log serialization failed.\"}");
            }
            catch
            {
                // Swallow secondary TextWriter failures too.
            }
        }
    }

    private static void WriteOptionalString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
            writer.WriteNull(name);
        else
            writer.WriteString(name, LogRedactor.RedactText(value));
    }

    private static void WriteOptionalInt(Utf8JsonWriter writer, string name, int? value)
    {
        if (value.HasValue)
            writer.WriteNumber(name, value.Value);
        else
            writer.WriteNull(name);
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

    private static void WritePropertyValue(Utf8JsonWriter writer, LogEventPropertyValue value)
    {
        switch (value)
        {
            case ScalarValue scalar:
                if (scalar.Value is null)
                {
                    writer.WriteNullValue();
                }
                else if (scalar.Value is bool b)
                {
                    writer.WriteBooleanValue(b);
                }
                else if (scalar.Value is int i)
                {
                    writer.WriteNumberValue(i);
                }
                else if (scalar.Value is long l)
                {
                    writer.WriteNumberValue(l);
                }
                else if (scalar.Value is decimal dec)
                {
                    writer.WriteNumberValue(dec);
                }
                else
                {
                    writer.WriteStringValue(LogRedactor.RedactText(scalar.Value.ToString()));
                }
                break;

            case SequenceValue seq:
                writer.WriteStartArray();
                foreach (var item in seq.Elements)
                {
                    WritePropertyValue(writer, item);
                }
                writer.WriteEndArray();
                break;

            case StructureValue structure:
                writer.WriteStartObject();
                foreach (var p in structure.Properties)
                {
                    writer.WritePropertyName(p.Name);
                    if (LogRedactor.IsSensitiveKey(p.Name))
                    {
                        writer.WriteStringValue(LogRedactor.RedactedValue);
                    }
                    else
                    {
                        WritePropertyValue(writer, p.Value);
                    }
                }
                writer.WriteEndObject();
                break;

            case DictionaryValue dict:
                writer.WriteStartObject();
                foreach (var kv in dict.Elements)
                {
                    var key = kv.Key.Value?.ToString() ?? string.Empty;
                    writer.WritePropertyName(key);
                    if (LogRedactor.IsSensitiveKey(key))
                    {
                        writer.WriteStringValue(LogRedactor.RedactedValue);
                    }
                    else
                    {
                        WritePropertyValue(writer, kv.Value);
                    }
                }
                writer.WriteEndObject();
                break;

            default:
                writer.WriteStringValue(LogRedactor.RedactText(value.ToString()));
                break;
        }
    }
}
