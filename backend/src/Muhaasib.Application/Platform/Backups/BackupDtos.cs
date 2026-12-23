using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Application.Platform.Backups;

/// <summary>
/// Authenticated inner payload encrypted inside an <see cref="Abstractions.EncryptedEnvelope"/> for §19 backups.
/// Placing integrity metadata inside the AES-256-GCM payload protects it against tampering.
/// </summary>
public sealed record BackupPackageDto(
    string FormatVersion,
    BackupIntegrityMetadata Metadata,
    TenantBackupDto Backup);

public sealed record BackupRecordDto(
    Guid Id,
    string Cadence,
    string Status,
    Guid? TriggeredByUserId,
    string? TriggeredByDeviceId,
    string? CorrelationId,
    DateTimeOffset StartedAt,
    DateTimeOffset CompletedAt,
    string SchemaVersion,
    string DbMigrationVersion,
    string BusinessName,
    int BranchCount,
    string? PlaintextSha256,
    string? CiphertextSha256,
    long? SizeBytes,
    bool IsEncrypted,
    int? EncryptionKeyVersion,
    string? EncryptionEnvelopeVersion,
    bool HasRecoveryWrapping,
    DateTimeOffset? LastVerifiedAt,
    string? LastVerificationStatus,
    string? LastVerificationSummary,
    string? FailureCode,
    string? FailureMessage,
    bool DownloadedByCurrentDevice,
    int DeliveredDeviceCount);

public sealed record BackupAlertDto(
    Guid Id,
    Guid? BackupRecordId,
    string Severity,
    string AlertType,
    string Message,
    string? CorrelationId,
    DateTimeOffset OccurredAt,
    DateTimeOffset? AcknowledgedAt,
    Guid? AcknowledgedByUserId,
    string? AcknowledgedByDeviceId);

public sealed record BackupDeviceDistributionDto(
    string DeviceId,
    string FriendlyName,
    string Platform,
    bool HasDownloadedLatest,
    DateTimeOffset? LastDownloadedAt);

public sealed record BackupStatusSummaryDto(
    BackupRecordDto? LatestDailyBackup,
    BackupRecordDto? LatestWeeklyBackup,
    BackupRecordDto? LatestSucceededBackup,
    BackupRecordDto? LatestVerifiedBackup,
    bool RecoveryKeyConfigured,
    int UnacknowledgedAlertCount,
    IReadOnlyList<BackupAlertDto> UnacknowledgedAlerts,
    IReadOnlyList<BackupDeviceDistributionDto> ActiveApprovedDevices,
    int RevokedDeviceCount);

public sealed record BackupDownloadResult(
    byte[] Content,
    string FileName,
    string ContentType,
    string PlaintextSha256,
    string CiphertextSha256,
    string SchemaVersion,
    string DbMigrationVersion,
    int EncryptionKeyVersion,
    bool HasRecoveryWrapping);

public sealed record BackupValidationResultDto(
    bool IsValid,
    string? ErrorCode,
    string? ErrorMessage,
    BackupIntegrityMetadata? Metadata,
    int? EncryptionKeyVersion,
    bool HasRecoveryWrapping);

public sealed record BackupDrillResultDto(
    Guid BackupRecordId,
    string Status,
    string Summary,
    DateTimeOffset VerifiedAt,
    string SchemaVersion,
    string DbMigrationVersion,
    int? EncryptionKeyVersion,
    bool HasRecoveryWrapping);
