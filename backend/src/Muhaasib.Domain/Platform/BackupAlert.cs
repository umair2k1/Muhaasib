using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Platform;

/// <summary>
/// Owner/developer-visible failure alert raised when an automated backup, manual backup,
/// or restore drill fails (§19). Ensures backup failures are never silent.
/// </summary>
public class BackupAlert
{
    public const int MaxSeverityLength = 16;
    public const int MaxAlertTypeLength = 64;
    public const int MaxMessageLength = 1000;
    public const int MaxCorrelationIdLength = 128;
    public const int MaxDeviceIdLength = 128;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid? BackupRecordId { get; private set; }
    public string Severity { get; private set; } = default!;
    public string AlertType { get; private set; } = default!;
    public string Message { get; private set; } = default!;
    public string? CorrelationId { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }

    public DateTimeOffset? AcknowledgedAt { get; private set; }
    public Guid? AcknowledgedByUserId { get; private set; }
    public string? AcknowledgedByDeviceId { get; private set; }

    public uint RowVersion { get; private set; }

    public bool IsAcknowledged => AcknowledgedAt.HasValue;

    private BackupAlert() { }

    public static BackupAlert Create(
        Guid tenantId,
        Guid? backupRecordId,
        string severity,
        string alertType,
        string message,
        DateTimeOffset occurredAt,
        string? correlationId = null,
        Guid? id = null)
    {
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_backup_alert", "TenantId is required.");

        if (severity != BackupAlertSeverity.Warning && severity != BackupAlertSeverity.Critical)
            throw new DomainValidationException("invalid_backup_alert", $"Invalid alert severity '{severity}'.");

        if (string.IsNullOrWhiteSpace(alertType))
            throw new DomainValidationException("invalid_backup_alert", "AlertType is required.");

        var scrubbedMessage = LogRedactor.RedactText(string.IsNullOrWhiteSpace(message) ? alertType : message.Trim());

        return new BackupAlert
        {
            Id = id ?? Guid.NewGuid(),
            TenantId = tenantId,
            BackupRecordId = backupRecordId,
            Severity = severity,
            AlertType = Truncate(alertType.Trim(), MaxAlertTypeLength)!,
            Message = Truncate(scrubbedMessage, MaxMessageLength)!,
            CorrelationId = Truncate(correlationId?.Trim(), MaxCorrelationIdLength),
            OccurredAt = occurredAt
        };
    }

    public void Acknowledge(Guid userId, string? deviceId, DateTimeOffset acknowledgedAt)
    {
        if (IsAcknowledged)
            throw new DomainValidationException("backup_alert_already_acknowledged", "This backup alert has already been acknowledged.");

        if (userId == Guid.Empty)
            throw new DomainValidationException("invalid_backup_alert", "Acknowledging UserId is required.");

        AcknowledgedByUserId = userId;
        AcknowledgedByDeviceId = Truncate(AttributionNormalizer.Normalize(deviceId), MaxDeviceIdLength);
        AcknowledgedAt = acknowledgedAt;
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
            return value;
        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
