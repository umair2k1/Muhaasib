using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Devices;

namespace Muhaasib.Application.Devices.GetDevices;

public class GetDevicesHandler : IRequestHandler<GetDevicesQuery, IReadOnlyList<DeviceDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetDevicesHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<IReadOnlyList<DeviceDto>> Handle(GetDevicesQuery request, CancellationToken ct)
    {
        var query = _db.Set<Device>()
            .AsNoTracking()
            .Where(d => d.TenantId == _scope.TenantId);

        if (DeviceStatus.TryNormalize(request.Status, out var status))
        {
            query = query.Where(d => d.Status == status);
        }

        var devices = await query
            .OrderBy(d => d.Status == DeviceStatus.Pending ? 0 : d.Status == DeviceStatus.Approved ? 1 : 2)
            .ThenByDescending(d => d.EnrolledAt)
            .ToListAsync(ct);

        return await DeviceQueryHelper.MapListAsync(_db, devices, ct);
    }
}
