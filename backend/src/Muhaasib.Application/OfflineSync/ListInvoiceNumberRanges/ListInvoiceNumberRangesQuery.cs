using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Identity;
using Muhaasib.Application.OfflineSync.AllocateInvoiceNumberRange;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.OfflineSync.ListInvoiceNumberRanges;

public record ListInvoiceNumberRangesQuery(
    Guid? BranchId = null,
    string? DeviceId = null,
    string? Status = null)
    : IRequest<IReadOnlyList<InvoiceNumberRangeDto>>, IRequiresPermission, IReadOnlyRequest
{
    public string RequiredPermission => "pos:checkout";
}

public class ListInvoiceNumberRangesHandler
    : IRequestHandler<ListInvoiceNumberRangesQuery, IReadOnlyList<InvoiceNumberRangeDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IClientRequestContext? _clientContext;

    public ListInvoiceNumberRangesHandler(
        IAppDbContext db,
        IAccessScope scope,
        IClientRequestContext? clientContext = null)
    {
        _db = db;
        _scope = scope;
        _clientContext = clientContext;
    }

    public async Task<IReadOnlyList<InvoiceNumberRangeDto>> Handle(ListInvoiceNumberRangesQuery request, CancellationToken ct)
    {
        var isOwner = await UserAccessLoader.IsLiveOwnerAsync(_db, _scope.TenantId, _scope.UserId, ct);
        var callerDeviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);

        var query = _db.Set<InvoiceNumberRange>()
            .AsNoTracking()
            .Where(r => r.TenantId == _scope.TenantId);

        if (request.BranchId.HasValue)
            query = query.Where(r => r.BranchId == request.BranchId.Value);

        if (!isOwner)
        {
            if (string.IsNullOrWhiteSpace(callerDeviceId))
                return Array.Empty<InvoiceNumberRangeDto>();
            query = query.Where(r => r.DeviceId == callerDeviceId);
        }
        else if (!string.IsNullOrWhiteSpace(request.DeviceId))
        {
            var filterDevice = request.DeviceId.Trim();
            query = query.Where(r => r.DeviceId == filterDevice);
        }

        if (!string.IsNullOrWhiteSpace(request.Status) &&
            InvoiceNumberRangeStatus.TryNormalize(request.Status, out var canonicalStatus))
        {
            query = query.Where(r => r.Status == canonicalStatus);
        }

        var rows = await query
            .OrderByDescending(r => r.AllocatedAt)
            .ThenBy(r => r.RangeStart)
            .ToListAsync(ct);

        return rows.Select(AllocateInvoiceNumberRangeHandler.MapDto).ToList();
    }
}
