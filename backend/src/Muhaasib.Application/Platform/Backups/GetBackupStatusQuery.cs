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

        var recordsQuery = _db.Set<BackupRecord>()
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId);

        // Query each summary slot directly so newer backups never evict older weekly/verified records.
        var latestDaily = await recordsQuery
            .Where(b => b.Cadence == BackupCadence.Daily)
            .OrderByDescending(b => b.CompletedAt)
            .FirstOrDefaultAsync(ct);

        var latestWeekly = await recordsQuery
            .Where(b => b.Cadence == BackupCadence.Weekly)
            .OrderByDescending(b => b.CompletedAt)
            .FirstOrDefaultAsync(ct);

        var latestSucceeded = await recordsQuery
            .Where(b => b.Status == BackupStatus.Succeeded)
            .OrderByDescending(b => b.CompletedAt)
            .FirstOrDefaultAsync(ct);

        var latestVerified = await recordsQuery
            .Where(b => b.LastVerifiedAt != null)
            .OrderByDescending(b => b.LastVerifiedAt)
            .FirstOrDefaultAsync(ct);

        var selectedIds = new[] { latestDaily?.Id, latestWeekly?.Id, latestSucceeded?.Id, latestVerified?.Id }
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToArray();

        var receipts = selectedIds.Length == 0
            ? new List<BackupDeliveryReceipt>()
            : await _db.Set<BackupDeliveryReceipt>()
                .AsNoTracking()
                .Where(r => r.TenantId == tenantId && selectedIds.Contains(r.BackupRecordId))
                .ToListAsync(ct);

        var receiptCountByBackup = receipts
            .GroupBy(r => r.BackupRecordId)
            .ToDictionary(g => g.Key, g => g.Count());
        var downloadedByMe = string.IsNullOrWhiteSpace(currentDeviceId)
            ? new HashSet<Guid>()
            : receipts
                .Where(r => string.Equals(r.DeviceId, currentDeviceId, StringComparison.Ordinal))
                .Select(r => r.BackupRecordId)
                .ToHashSet();

        BackupRecordDto? Map(BackupRecord? r) => r is null
            ? null
            : BackupPackageHelper.ToDto(
                r,
                downloadedByMe.Contains(r.Id),
                receiptCountByBackup.GetValueOrDefault(r.Id, 0));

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
            .ToDictionaryAsync(x => x.DeviceId, x => x.LastDownloadedAt, StringComparer.Ordinal, ct);

        var latestSucceededDeviceIds = latestSucceeded is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : receipts
                .Where(r => r.BackupRecordId == latestSucceeded.Id)
                .Select(r => r.DeviceId)
                .ToHashSet(StringComparer.Ordinal);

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
