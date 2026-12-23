using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Platform;

public static class DiagnosticLogLevel
{
    public const string Verbose = "Verbose";
    public const string Debug = "Debug";
    public const string Information = "Information";
    public const string Warning = "Warning";
    public const string Error = "Error";
    public const string Critical = "Critical";
    public const string Fatal = "Fatal";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Verbose, Debug, Information, Warning, Error, Critical, Fatal
    };

    public static string Normalize(string? severity)
    {
        if (string.IsNullOrWhiteSpace(severity))
            throw new DomainValidationException("invalid_diagnostic_severity", "Diagnostic severity is required.");

        var trimmed = severity.Trim();
        if (string.Equals(trimmed, Verbose, StringComparison.OrdinalIgnoreCase)) return Verbose;
        if (string.Equals(trimmed, Debug, StringComparison.OrdinalIgnoreCase)) return Debug;
        if (string.Equals(trimmed, Information, StringComparison.OrdinalIgnoreCase)) return Information;
        if (string.Equals(trimmed, "Info", StringComparison.OrdinalIgnoreCase)) return Information;
        if (string.Equals(trimmed, Warning, StringComparison.OrdinalIgnoreCase)) return Warning;
        if (string.Equals(trimmed, "Warn", StringComparison.OrdinalIgnoreCase)) return Warning;
        if (string.Equals(trimmed, Error, StringComparison.OrdinalIgnoreCase)) return Error;
        if (string.Equals(trimmed, Critical, StringComparison.OrdinalIgnoreCase)) return Critical;
        if (string.Equals(trimmed, Fatal, StringComparison.OrdinalIgnoreCase)) return Fatal;

        throw new DomainValidationException("invalid_diagnostic_severity", $"Unsupported diagnostic severity '{severity}'.");
    }
}

/// <summary>
/// Append-only persisted structured backend log entry (§20.2, §20.4) supporting owner diagnostic
/// search and redacted export bundles.
/// </summary>
public class DiagnosticLogEntry
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
    public string Severity { get; private set; } = default!;
    public string? CorrelationId { get; private set; }
    public string? OperationId { get; private set; }
    public Guid? UserId { get; private set; }
    public string? DeviceId { get; private set; }
    public string? AppVersion { get; private set; }
    public string? BackendVersion { get; private set; }
    public string? Module { get; private set; }
    public string? Action { get; private set; }
    public string? Endpoint { get; private set; }
    public string? Method { get; private set; }
    public int? StatusCode { get; private set; }
    public string? ErrorCode { get; private set; }
    public string? SyncState { get; private set; }
    public int? RetryCount { get; private set; }
    public string Message { get; private set; } = default!;
    public string? Exception { get; private set; }
    public string? StackTrace { get; private set; }
    public string? PropertiesJson { get; private set; }

    private DiagnosticLogEntry() { }

    public static DiagnosticLogEntry Create(
        Guid tenantId,
        DateTimeOffset occurredAt,
        string severity,
        string message,
        string? correlationId = null,
        string? operationId = null,
        Guid? userId = null,
        string? deviceId = null,
        string? appVersion = null,
        string? backendVersion = null,
        string? module = null,
        string? action = null,
        string? endpoint = null,
        string? method = null,
        int? statusCode = null,
        string? errorCode = null,
        string? syncState = null,
        int? retryCount = null,
        string? exception = null,
        string? stackTrace = null,
        string? propertiesJson = null)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (retryCount is < 0)
            throw new DomainValidationException("invalid_retry_count", "Retry count cannot be negative.");

        var normalizedSeverity = DiagnosticLogLevel.Normalize(severity);
        var sanitizedMessage = LogRedactor.RedactDiagnosticsNullableText(message, 2000) ?? "(empty log message)";

        return new DiagnosticLogEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            OccurredAt = occurredAt.ToUniversalTime(),
            Severity = normalizedSeverity,
            CorrelationId = Bound(correlationId, 64),
            OperationId = AttributionNormalizer.Normalize(operationId),
            UserId = userId == Guid.Empty ? null : userId,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            AppVersion = Bound(appVersion, 64),
            BackendVersion = Bound(backendVersion, 64),
            Module = Bound(module, 64, redactPii: true),
            Action = Bound(action, 128, redactPii: true),
            Endpoint = Bound(endpoint, 256, redactPii: true),
            Method = Bound(method, 16),
            StatusCode = statusCode,
            ErrorCode = Bound(errorCode, 128, redactPii: true),
            SyncState = Bound(syncState, 32),
            RetryCount = retryCount,
            Message = sanitizedMessage,
            Exception = LogRedactor.RedactDiagnosticsNullableText(exception, 2000),
            StackTrace = LogRedactor.RedactDiagnosticsNullableText(stackTrace, 8000),
            PropertiesJson = LogRedactor.RedactDiagnosticsJson(propertiesJson)
        };
    }

    private static string? Bound(string? value, int maxLength, bool redactPii = false)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var cleaned = redactPii
            ? LogRedactor.RedactDiagnosticsText(value).Trim()
            : value.Replace("\0", string.Empty, StringComparison.Ordinal).Trim();
        if (cleaned.Length == 0)
            return null;
        return cleaned.Length <= maxLength ? cleaned : cleaned[..maxLength];
    }
}
