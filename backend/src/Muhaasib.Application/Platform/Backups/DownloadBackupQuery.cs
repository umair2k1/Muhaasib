using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Application.Platform.Backups;

/// <summary>
/// Downloads an encrypted backup envelope to an approved owner device, verifies ciphertext SHA-256
/// integrity on read, and records a delivery receipt for device-distribution tracking (§19).
/// </summary>
public sealed record DownloadBackupQuery(Guid BackupId)
    : IRequest<BackupDownloadResult>, IRequiresOwner, IOnlineOnlyOperation;

public sealed class DownloadBackupHandler : IRequestHandler<DownloadBackupQuery, BackupDownloadResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IClientRequestContext _clientContext;
    private readonly IObjectStorageService _objectStorage;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly BackupOptions _backupOptions;

    public DownloadBackupHandler(
        IAppDbContext db,
        IAccessScope scope,
        IClientRequestContext clientContext,
        IObjectStorageService objectStorage,
        IBusinessClock clock,
        IAuditWriter audit,
        IOptions<BackupOptions>? backupOptions = null)
    {
        _db = db;
        _scope = scope;
        _clientContext = clientContext;
        _objectStorage = objectStorage;
        _clock = clock;
        _audit = audit;
        _backupOptions = backupOptions?.Value ?? new BackupOptions();
    }

    public async Task<BackupDownloadResult> Handle(DownloadBackupQuery request, CancellationToken ct)
    {
        var tenantId = _scope.TenantId;
        var record = await _db.Set<BackupRecord>()
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Id == request.BackupId, ct);

        if (record is null)
            throw new DomainException("backup_not_found", "Backup record was not found.");

        if (record.Status != BackupStatus.Succeeded
            || !record.IsEncrypted
            || string.IsNullOrWhiteSpace(record.StorageBucket)
            || string.IsNullOrWhiteSpace(record.StorageKey)
            || string.IsNullOrWhiteSpace(record.PlaintextSha256)
            || string.IsNullOrWhiteSpace(record.CiphertextSha256)
            || !record.EncryptionKeyVersion.HasValue)
        {
            throw new DomainException("backup_not_downloadable", "Only succeeded encrypted backups can be downloaded.");
        }

        var maxBytes = _backupOptions.MaxBackupArtifactBytes;
        if (maxBytes > 0 && record.SizeBytes.HasValue && record.SizeBytes.Value > maxBytes)
            throw new DomainException("backup_artifact_too_large", $"Encrypted backup exceeds the configured maximum download size ({maxBytes} bytes).");

        var stored = await _objectStorage.GetAsync(record.StorageBucket, record.StorageKey, ct);
        if (stored is null || stored.Content.Length == 0)
            throw new DomainException("backup_not_found", "Encrypted backup artifact is missing from object storage.");

        if (maxBytes > 0 && stored.Content.LongLength > maxBytes)
            throw new DomainException("backup_artifact_too_large", $"Encrypted backup exceeds the configured maximum download size ({maxBytes} bytes).");

        var actualCiphertextHash = BackupPackageHelper.ComputeSha256Hex(stored.Content);
        if (!string.Equals(actualCiphertextHash, record.CiphertextSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException(
                "backup_integrity_check_failed",
                "Encrypted backup artifact failed SHA-256 integrity verification.");
        }

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            var receipt = BackupDeliveryReceipt.Create(
                tenantId,
                record.Id,
                deviceId,
                _scope.UserId,
                _clock.UtcNow);
            await _db.ExecuteRawSqlAsync(
                @"INSERT INTO public.backup_delivery_receipts (id, tenant_id, backup_record_id, device_id, downloaded_by_user_id, downloaded_at)
                  VALUES ({0}, {1}, {2}, {3}, {4}, {5})
                  ON CONFLICT (tenant_id, backup_record_id, device_id) DO NOTHING",
                new object[] { receipt.Id, receipt.TenantId, receipt.BackupRecordId, receipt.DeviceId, receipt.DownloadedByUserId, receipt.DownloadedAt },
                ct);
        }

        await _audit.WriteAsync(
            branchId: null,
            action: "backup.downloaded",
            entityType: nameof(BackupRecord),
            entityId: record.Id.ToString("D"),
            changes: new
            {
                record.Cadence,
                record.SchemaVersion,
                record.DbMigrationVersion,
                record.EncryptionKeyVersion,
                record.HasRecoveryWrapping,
                record.CiphertextSha256,
                DeviceId = deviceId
            },
            ct: ct);

        await _db.SaveChangesAsync(ct);

        var fileName = $"muhaasib-backup-{record.Cadence.ToLowerInvariant()}-{record.CompletedAt:yyyyMMddHHmmss}.envelope.json";
        return new BackupDownloadResult(
            stored.Content,
            fileName,
            "application/json",
            record.PlaintextSha256,
            record.CiphertextSha256,
            record.SchemaVersion,
            record.DbMigrationVersion,
            record.EncryptionKeyVersion.Value,
            record.HasRecoveryWrapping);
    }
}
