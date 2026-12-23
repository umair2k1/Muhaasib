using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Platform;

/// <summary>
/// Persisted catalog record of an automated (daily/weekly) or manual encrypted business backup (§19).
/// Preserved across tenant restores so backup history and auditability survive rollback.
/// </summary>
public class BackupRecord
{
    public const int MaxCadenceLength = 16;
    public const int MaxStatusLength = 16;
    public const int MaxSchemaVersionLength = 32;
    public const int MaxMigrationVersionLength = 128;
    public const int MaxBusinessNameLength = 200;
    public const int MaxStorageBucketLength = 128;
    public const int MaxStorageKeyLength = 512;
    public const int MaxSha256Length = 64;
    public const int MaxEnvelopeVersionLength = 16;
    public const int MaxDeviceIdLength = 128;
    public const int MaxCorrelationIdLength = 128;
    public const int MaxVerificationStatusLength = 16;
    public const int MaxVerificationSummaryLength = 1000;
    public const int MaxFailureCodeLength = 100;
    public const int MaxFailureMessageLength = 1000;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string Cadence { get; private set; } = default!;
    public string Status { get; private set; } = default!;
    public Guid? TriggeredByUserId { get; private set; }
    public string? TriggeredByDeviceId { get; private set; }
    public string? CorrelationId { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset CompletedAt { get; private set; }

    public string SchemaVersion { get; private set; } = default!;
    public string DbMigrationVersion { get; private set; } = default!;
    public string BusinessName { get; private set; } = default!;
    public int BranchCount { get; private set; }

    public string? StorageBucket { get; private set; }
    public string? StorageKey { get; private set; }
    public string? PlaintextSha256 { get; private set; }
    public string? CiphertextSha256 { get; private set; }
    public long? SizeBytes { get; private set; }

    public bool IsEncrypted { get; private set; }
    public int? EncryptionKeyVersion { get; private set; }
    public string? EncryptionEnvelopeVersion { get; private set; }
    public bool HasRecoveryWrapping { get; private set; }

    public DateTimeOffset? LastVerifiedAt { get; private set; }
    public string? LastVerificationStatus { get; private set; }
    public string? LastVerificationSummary { get; private set; }

    public string? FailureCode { get; private set; }
    public string? FailureMessage { get; private set; }

    public uint RowVersion { get; private set; }

    private BackupRecord() { }

    public static BackupRecord CreateSucceeded(
        Guid tenantId,
        string cadence,
        string schemaVersion,
        string dbMigrationVersion,
        string businessName,
        int branchCount,
        string storageBucket,
        string storageKey,
        string plaintextSha256,
        string ciphertextSha256,
        long sizeBytes,
        int encryptionKeyVersion,
        string encryptionEnvelopeVersion,
        bool hasRecoveryWrapping,
        DateTimeOffset startedAt,
        DateTimeOffset completedAt,
        Guid? triggeredByUserId = null,
        string? triggeredByDeviceId = null,
        string? correlationId = null,
        Guid? id = null)
    {
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_backup_record", "TenantId is required.");

        var normalizedCadence = BackupCadence.Normalize(cadence);
        if (string.IsNullOrWhiteSpace(schemaVersion))
            throw new DomainValidationException("invalid_backup_record", "SchemaVersion is required.");
        if (string.IsNullOrWhiteSpace(dbMigrationVersion))
            throw new DomainValidationException("invalid_backup_record", "DbMigrationVersion is required.");
        if (branchCount < 0)
            throw new DomainValidationException("invalid_backup_record", "BranchCount cannot be negative.");
        if (string.IsNullOrWhiteSpace(storageBucket) || string.IsNullOrWhiteSpace(storageKey))
            throw new DomainValidationException("invalid_backup_record", "Storage coordinates are required.");
        if (sizeBytes < 0)
            throw new DomainValidationException("invalid_backup_record", "SizeBytes cannot be negative.");
        if (encryptionKeyVersion < 1)
            throw new DomainValidationException("invalid_backup_record", "EncryptionKeyVersion must be >= 1.");
        if (string.IsNullOrWhiteSpace(encryptionEnvelopeVersion))
            throw new DomainValidationException("invalid_backup_record", "EncryptionEnvelopeVersion is required.");

        var normalizedPlainSha = NormalizeSha256(plaintextSha256, nameof(plaintextSha256));
        var normalizedCipherSha = NormalizeSha256(ciphertextSha256, nameof(ciphertextSha256));

        return new BackupRecord
        {
            Id = id ?? Guid.NewGuid(),
            TenantId = tenantId,
            Cadence = normalizedCadence,
            Status = BackupStatus.Succeeded,
            TriggeredByUserId = triggeredByUserId,
            TriggeredByDeviceId = Truncate(AttributionNormalizer.Normalize(triggeredByDeviceId), MaxDeviceIdLength),
            CorrelationId = Truncate(correlationId?.Trim(), MaxCorrelationIdLength),
            StartedAt = startedAt,
            CompletedAt = completedAt < startedAt ? startedAt : completedAt,
            SchemaVersion = Truncate(schemaVersion.Trim(), MaxSchemaVersionLength)!,
            DbMigrationVersion = Truncate(dbMigrationVersion.Trim(), MaxMigrationVersionLength)!,
            BusinessName = Truncate(string.IsNullOrWhiteSpace(businessName) ? tenantId.ToString("D") : businessName.Trim(), MaxBusinessNameLength)!,
            BranchCount = branchCount,
            StorageBucket = Truncate(storageBucket.Trim(), MaxStorageBucketLength),
            StorageKey = Truncate(storageKey.Trim(), MaxStorageKeyLength),
            PlaintextSha256 = normalizedPlainSha,
            CiphertextSha256 = normalizedCipherSha,
            SizeBytes = sizeBytes,
            IsEncrypted = true,
            EncryptionKeyVersion = encryptionKeyVersion,
            EncryptionEnvelopeVersion = Truncate(encryptionEnvelopeVersion.Trim(), MaxEnvelopeVersionLength),
            HasRecoveryWrapping = hasRecoveryWrapping
        };
    }

    public static BackupRecord CreateFailed(
        Guid tenantId,
        string cadence,
        string schemaVersion,
        string dbMigrationVersion,
        string businessName,
        int branchCount,
        string failureCode,
        string failureMessage,
        DateTimeOffset startedAt,
        DateTimeOffset completedAt,
        Guid? triggeredByUserId = null,
        string? triggeredByDeviceId = null,
        string? correlationId = null,
        Guid? id = null)
    {
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_backup_record", "TenantId is required.");

        var normalizedCadence = BackupCadence.Normalize(cadence);
        var scrubbedMessage = LogRedactor.RedactText(string.IsNullOrWhiteSpace(failureMessage) ? "Backup failed." : failureMessage.Trim());

        return new BackupRecord
        {
            Id = id ?? Guid.NewGuid(),
            TenantId = tenantId,
            Cadence = normalizedCadence,
            Status = BackupStatus.Failed,
            TriggeredByUserId = triggeredByUserId,
            TriggeredByDeviceId = Truncate(AttributionNormalizer.Normalize(triggeredByDeviceId), MaxDeviceIdLength),
            CorrelationId = Truncate(correlationId?.Trim(), MaxCorrelationIdLength),
            StartedAt = startedAt,
            CompletedAt = completedAt < startedAt ? startedAt : completedAt,
            SchemaVersion = Truncate(string.IsNullOrWhiteSpace(schemaVersion) ? "unknown" : schemaVersion.Trim(), MaxSchemaVersionLength)!,
            DbMigrationVersion = Truncate(string.IsNullOrWhiteSpace(dbMigrationVersion) ? "unknown" : dbMigrationVersion.Trim(), MaxMigrationVersionLength)!,
            BusinessName = Truncate(string.IsNullOrWhiteSpace(businessName) ? tenantId.ToString("D") : businessName.Trim(), MaxBusinessNameLength)!,
            BranchCount = Math.Max(0, branchCount),
            IsEncrypted = false,
            FailureCode = Truncate(string.IsNullOrWhiteSpace(failureCode) ? "backup_failed" : failureCode.Trim(), MaxFailureCodeLength),
            FailureMessage = Truncate(scrubbedMessage, MaxFailureMessageLength)
        };
    }

    public void RecordVerificationResult(string status, string summary, DateTimeOffset verifiedAt)
    {
        if (Status != BackupStatus.Succeeded)
            throw new DomainValidationException("backup_not_downloadable", "Only succeeded backups can record restore-drill verification results.");

        if (status != BackupVerificationStatus.Passed && status != BackupVerificationStatus.Failed)
            throw new DomainValidationException("invalid_backup_record", $"Invalid verification status '{status}'.");

        var scrubbedSummary = LogRedactor.RedactText(string.IsNullOrWhiteSpace(summary) ? status : summary.Trim());
        LastVerifiedAt = verifiedAt;
        LastVerificationStatus = status;
        LastVerificationSummary = Truncate(scrubbedSummary, MaxVerificationSummaryLength);
    }

    private static string NormalizeSha256(string value, string paramName)
    {
        var trimmed = value?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length != MaxSha256Length || !trimmed.All(Uri.IsHexDigit))
            throw new DomainValidationException("invalid_backup_record", $"{paramName} must be a 64-character hex SHA-256 digest.");
        return trimmed;
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
            return value;
        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
