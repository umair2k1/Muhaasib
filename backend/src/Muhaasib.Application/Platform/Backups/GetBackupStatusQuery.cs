using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Platform;
using Muhaasib.Domain.Security;

namespace Muhaasib.Application.Platform.Backups;

public sealed record GetBackupStatusQuery : IRequest<BackupStatusSummaryDto>, IRequiresOwner, IReadOnlyRequest;

public sealed class GetBackupStatusHandler : IRequestHandler<GetBackupStatusQuery, BackupStatusSummaryDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IClientRequestContext _clientContext;

    public GetBackupStatusHandler(
        IAppDbContext db,
        IAccessScope scope,
        IClientRequestContext clientContext)
    {
        _db = db;
        _scope = scope;
        _clientContext = clientContext;
    }

    public async Task<BackupStatusSummaryDto> Handle(GetBackupStatusQuery request, CancellationToken ct)
    {
        var tenantId = _scope.TenantId;
        var currentDeviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);

        var recentRecords = await _db.Set<BackupRecord>()
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId)
            .OrderByDescending(b => b.CompletedAt)
            .Take(200)
            .ToListAsync(ct);

        var recordIds = recentRecords.Select(r => r.Id).ToArray();
        var receipts = recordIds.Length == 0
            ? new List<BackupDeliveryReceipt>()
            : await _db.Set<BackupDeliveryReceipt>()
                .AsNoTracking()
                .Where(r => r.TenantId == tenantId && recordIds.Contains(r.BackupRecordId))
                .ToListAsync(ct);

        var receiptCountByBackup = receipts
            .GroupBy(r => r.BackupRecordId)
            .ToDictionary(g => g.Key, g => g.Count());
        var downloadedByMe = string.IsNullOrWhiteSpace(currentDeviceId)
            ? new HashSet<Guid>()
            : receipts
                .Where(r => string.Equals(r.DeviceId, currentDeviceId, StringComparison.OrdinalIgnoreCase))
                .Select(r => r.BackupRecordId)
                .ToHashSet();

        BackupRecordDto? Map(BackupRecord? r) => r is null
            ? null
            : BackupPackageHelper.ToDto(
                r,
                downloadedByMe.Contains(r.Id),
                receiptCountByBackup.GetValueOrDefault(r.Id, 0));

        var latestDaily = recentRecords.FirstOrDefault(r => r.Cadence == BackupCadence.Daily);
        var latestWeekly = recentRecords.FirstOrDefault(r => r.Cadence == BackupCadence.Weekly);
        var latestSucceeded = recentRecords.FirstOrDefault(r => r.Status == BackupStatus.Succeeded);
        var latestVerified = recentRecords
            .Where(r => r.LastVerifiedAt.HasValue)
            .OrderByDescending(r => r.LastVerifiedAt)
            .FirstOrDefault();

        var recoveryKeyConfigured = await _db.Set<TenantEncryptionKey>()
            .AsNoTracking()
            .AnyAsync(k =>
                k.TenantId == tenantId
                && k.Status == EncryptionKeyStatus.Active
                && k.RecoveryWrappedKey != null
                && k.RecoveryKdfSalt != null
                && k.RecoveryKdfParams != null, ct);

        var unackedAlerts = await _db.Set<BackupAlert>()
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId && a.AcknowledgedAt == null)
            .OrderByDescending(a => a.OccurredAt)
            .Take(50)
            .ToListAsync(ct);

        var unackedAlertCount = await _db.Set<BackupAlert>()
            .AsNoTracking()
            .CountAsync(a => a.TenantId == tenantId && a.AcknowledgedAt == null, ct);

        // Exclude revoked/pending/rejected devices from backup distribution coverage (§18.2 / §19).
        var devices = await _db.Set<Device>()
            .AsNoTracking()
            .Where(d => d.TenantId == tenantId)
            .OrderBy(d => d.FriendlyName)
            .ToListAsync(ct);

        var activeApprovedDevices = devices
            .Where(d => d.Status == DeviceStatus.Approved)
            .ToList();
        var revokedDeviceCount = devices.Count(d => d.Status == DeviceStatus.Revoked);

        var deviceReceipts = await _db.Set<BackupDeliveryReceipt>()
            .AsNoTracking()
            .Where(r => r.TenantId == tenantId)
            .GroupBy(r => r.DeviceId)
            .Select(g => new { DeviceId = g.Key, LastDownloadedAt = g.Max(x => x.DownloadedAt) })
            .ToDictionaryAsync(x => x.DeviceId, x => x.LastDownloadedAt, StringComparer.OrdinalIgnoreCase, ct);

        var latestSucceededDeviceIds = latestSucceeded is null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : receipts
                .Where(r => r.BackupRecordId == latestSucceeded.Id)
                .Select(r => r.DeviceId)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var distribution = activeApprovedDevices
            .Select(d => new BackupDeviceDistributionDto(
                d.DeviceId,
                d.FriendlyName,
                d.Platform,
                latestSucceededDeviceIds.Contains(d.DeviceId),
                deviceReceipts.TryGetValue(d.DeviceId, out var dt) ? dt : null))
            .ToList();

        return new BackupStatusSummaryDto(
            Map(latestDaily),
            Map(latestWeekly),
            Map(latestSucceeded),
            Map(latestVerified),
            recoveryKeyConfigured,
            unackedAlertCount,
            unackedAlerts.Select(BackupPackageHelper.ToDto).ToList(),
            distribution,
            revokedDeviceCount);
    }
}
