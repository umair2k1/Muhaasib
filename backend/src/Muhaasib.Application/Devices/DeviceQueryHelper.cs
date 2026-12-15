using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Devices;

internal static class DeviceQueryHelper
{
    public static async Task<IReadOnlyList<DeviceDto>> MapListAsync(
        IAppDbContext db,
        IReadOnlyList<Device> devices,
        CancellationToken ct)
    {
        if (devices.Count == 0)
            return Array.Empty<DeviceDto>();

        var userIds = devices
            .SelectMany(d => new Guid?[] { d.RequestedByUserId, d.ApprovedByUserId, d.RevokedByUserId })
            .Where(id => id.HasValue && id.Value != Guid.Empty)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();

        var userNames = userIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Set<User>().IgnoreQueryFilters()
                .AsNoTracking()
                .Where(u => userIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);

        return devices.Select(d => Map(d, userNames)).ToList();
    }

    public static async Task<DeviceDto> MapOneAsync(IAppDbContext db, Device device, CancellationToken ct)
    {
        var list = await MapListAsync(db, new[] { device }, ct);
        return list[0];
    }

    private static DeviceDto Map(Device d, IReadOnlyDictionary<Guid, string> userNames)
    {
        userNames.TryGetValue(d.RequestedByUserId, out var reqName);
        string? appName = null;
        if (d.ApprovedByUserId.HasValue)
            userNames.TryGetValue(d.ApprovedByUserId.Value, out appName);
        string? revName = null;
        if (d.RevokedByUserId.HasValue)
            userNames.TryGetValue(d.RevokedByUserId.Value, out revName);

        return new DeviceDto(
            d.Id,
            d.DeviceId,
            d.FriendlyName,
            d.Platform,
            d.Status,
            d.RequestedByUserId,
            reqName,
            d.EnrolledAt,
            d.ApprovedByUserId,
            appName,
            d.ApprovedAt,
            d.RevokedByUserId,
            revName,
            d.RevokedAt,
            d.RevocationReason,
            d.RowVersion);
    }
}
