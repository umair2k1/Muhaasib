using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Application.Platform.Backups;

/// <summary>
/// Produces encrypted full-business backup packages (§19), verifies them during restore drills,
/// and guarantees failures persist alerts and notify operators without ever swallowing errors.
/// </summary>
public interface IBackupArtifactService
{
    /// <summary>
    /// Runs an encrypted backup for a tenant (never uploading plaintext JSON to object storage).
    /// On failure, persists a failed <see cref="BackupRecord"/> and critical <see cref="BackupAlert"/>
    /// in an isolated transaction and invokes <see cref="IBackupFailureNotifier"/>.
    /// </summary>
    Task<BackupRecordDto> CreateEncryptedBackupAsync(
        Guid tenantId,
        string cadence,
        Guid? triggeredByUserId = null,
        string? triggeredByDeviceId = null,
        string? correlationId = null,
        CancellationToken ct = default);

    /// <summary>
    /// Runs an encrypted backup committing the succeeded <see cref="BackupRecord"/> and audit entry
    /// in the caller's database context/transaction so it commits atomically with an outer idempotency key.
    /// On failure, performs compensating object cleanup and persists failure alerts in an isolated transaction.
    /// </summary>
    Task<BackupRecordDto> CreateEncryptedBackupInCurrentTransactionAsync(
        IAppDbContext db,
        IAuditWriter audit,
        Guid tenantId,
        string cadence,
        Guid? triggeredByUserId = null,
        string? triggeredByDeviceId = null,
        string? correlationId = null,
        CancellationToken ct = default);

    /// <summary>
    /// Produces an encrypted backup artifact bytes + metadata for CLI export without requiring Hangfire.
    /// </summary>
    Task<(byte[] EnvelopeBytes, BackupIntegrityMetadata Metadata, int KeyVersion, bool HasRecoveryWrapping)> BuildEncryptedEnvelopeAsync(
        Guid tenantId,
        string cadence,
        CancellationToken ct = default);

    /// <summary>
    /// Verifies a tenant's encrypted backup artifact (ciphertext SHA-256, decryption via versioned key,
    /// plaintext SHA-256, schema version, migration compatibility, tenant ID) and persists verification
    /// evidence (or a critical <see cref="BackupAlert"/> on failure).
    /// </summary>
    Task<BackupDrillResultDto> VerifyLatestBackupAsync(
        Guid tenantId,
        Guid? backupRecordId = null,
        string? correlationId = null,
        CancellationToken ct = default);
}

/// <summary>
/// Optional outbound alerting channel (e.g. webhook) invoked when a backup or restore drill fails.
/// Implementations must scrub secrets and isolate network errors so alerting never masks root failures.
/// </summary>
public interface IBackupFailureNotifier
{
    Task NotifyFailureAsync(
        Guid tenantId,
        string alertType,
        string severity,
        string message,
        string? correlationId,
        DateTimeOffset occurredAt,
        CancellationToken ct = default);
}
