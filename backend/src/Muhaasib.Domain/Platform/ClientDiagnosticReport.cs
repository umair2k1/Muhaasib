using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Platform;

public static class DiagnosticSeverity
{
    public const string Warning = "Warning";
    public const string Error = "Error";
    public const string Critical = "Critical";
    public const string Fatal = "Fatal";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Warning, Error, Critical, Fatal
    };

    public static string Normalize(string? severity)
    {
        if (string.IsNullOrWhiteSpace(severity))
            throw new DomainValidationException("invalid_diagnostic_severity", "Diagnostic severity is required.");

        var trimmed = severity.Trim();
        if (string.Equals(trimmed, Warning, StringComparison.OrdinalIgnoreCase)) return Warning;
        if (string.Equals(trimmed, Error, StringComparison.OrdinalIgnoreCase)) return Error;
        if (string.Equals(trimmed, Critical, StringComparison.OrdinalIgnoreCase)) return Critical;
        if (string.Equals(trimmed, Fatal, StringComparison.OrdinalIgnoreCase)) return Fatal;

        throw new DomainValidationException("invalid_diagnostic_severity", $"Unsupported diagnostic severity '{severity}'.");
    }
}

public class ClientDiagnosticReport
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid? BranchId { get; private set; }
    public Guid? UserId { get; private set; }
    public string? DeviceId { get; private set; }
    public string? CorrelationId { get; private set; }
    public string? OperationId { get; private set; }
    public string Severity { get; private set; } = default!;
    public string Category { get; private set; } = default!;
    public string Module { get; private set; } = default!;
    public string? Action { get; private set; }
    public string? AppVersion { get; private set; }
    public string? ErrorCode { get; private set; }
    public string Message { get; private set; } = default!;
    public string? StackTrace { get; private set; }
    public string? SyncState { get; private set; }
    public int? RetryCount { get; private set; }
    public string? MetadataJson { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
    public DateTimeOffset UploadedAt { get; private set; }

    private ClientDiagnosticReport() { }

    public static ClientDiagnosticReport Create(
        Guid tenantId,
        Guid? branchId,
        Guid? userId,
        string? deviceId,
        string? correlationId,
        string? operationId,
        string severity,
        string category,
        string module,
        string? action,
        string? appVersion,
        string? errorCode,
        string message,
        string? stackTrace,
        string? syncState,
        int? retryCount,
        string? metadataJson,
        DateTimeOffset occurredAt,
        DateTimeOffset uploadedAt)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (string.IsNullOrWhiteSpace(category))
            throw new DomainValidationException("diagnostic_category_required", "Diagnostic category is required.");
        if (string.IsNullOrWhiteSpace(module))
            throw new DomainValidationException("diagnostic_module_required", "Diagnostic module is required.");
        if (string.IsNullOrWhiteSpace(message))
            throw new DomainValidationException("diagnostic_message_required", "Diagnostic message is required.");
        if (retryCount is < 0)
            throw new DomainValidationException("invalid_retry_count", "Retry count cannot be negative.");

        var normalizedSeverity = DiagnosticSeverity.Normalize(severity);
        var sanitizedMessage = LogRedactor.RedactNullableText(message, 2000)
            ?? throw new DomainValidationException("diagnostic_message_required", "Diagnostic message is required.");

        return new ClientDiagnosticReport
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = branchId,
            UserId = userId == Guid.Empty ? null : userId,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            CorrelationId = Bound(correlationId, 64),
            OperationId = AttributionNormalizer.Normalize(operationId),
            Severity = normalizedSeverity,
            Category = Bound(category, 64)!,
            Module = Bound(module, 64)!,
            Action = Bound(action, 128),
            AppVersion = Bound(appVersion, 64),
            ErrorCode = Bound(errorCode, 128),
            Message = sanitizedMessage,
            StackTrace = LogRedactor.RedactNullableText(stackTrace, 8000),
            SyncState = Bound(syncState, 32),
            RetryCount = retryCount,
            MetadataJson = LogRedactor.RedactJson(metadataJson),
            OccurredAt = occurredAt.ToUniversalTime(),
            UploadedAt = uploadedAt.ToUniversalTime()
        };
    }

    public static ClientDiagnosticReport Rehydrate(
        Guid id,
        Guid tenantId,
        Guid? branchId,
        Guid? userId,
        string? deviceId,
        string? correlationId,
        string? operationId,
        string severity,
        string category,
        string module,
        string? action,
        string? appVersion,
        string? errorCode,
        string message,
        string? stackTrace,
        string? syncState,
        int? retryCount,
        string? metadataJson,
        DateTimeOffset occurredAt,
        DateTimeOffset uploadedAt)
    {
        return new ClientDiagnosticReport
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            UserId = userId,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            CorrelationId = Bound(correlationId, 64),
            OperationId = AttributionNormalizer.Normalize(operationId),
            Severity = DiagnosticSeverity.Normalize(severity),
            Category = Bound(category, 64)!,
            Module = Bound(module, 64)!,
            Action = Bound(action, 128),
            AppVersion = Bound(appVersion, 64),
            ErrorCode = Bound(errorCode, 128),
            Message = LogRedactor.RedactNullableText(message, 2000) ?? string.Empty,
            StackTrace = LogRedactor.RedactNullableText(stackTrace, 8000),
            SyncState = Bound(syncState, 32),
            RetryCount = retryCount,
            MetadataJson = LogRedactor.RedactJson(metadataJson),
            OccurredAt = occurredAt.ToUniversalTime(),
            UploadedAt = uploadedAt.ToUniversalTime()
        };
    }

    private static string? Bound(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var trimmed = value.Replace("\0", string.Empty, StringComparison.Ordinal).Trim();
        if (trimmed.Length == 0)
            return null;
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
