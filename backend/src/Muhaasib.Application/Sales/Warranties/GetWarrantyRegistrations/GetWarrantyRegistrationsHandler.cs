using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Sales.Warranties.GetWarrantyRegistrations;

public class GetWarrantyRegistrationsHandler
    : IRequestHandler<GetWarrantyRegistrationsQuery, PagedResult<WarrantyRegistrationDto>>
{
    private readonly IAppDbContext _db;

    public GetWarrantyRegistrationsHandler(IAppDbContext db) => _db = db;

    public async Task<PagedResult<WarrantyRegistrationDto>> Handle(
        GetWarrantyRegistrationsQuery request, CancellationToken ct)
    {
        var query =
            from w in _db.Set<WarrantyRegistration>().AsNoTracking()
            join s in _db.Set<Sale>().AsNoTracking() on w.SaleId equals s.Id
            join b in _db.Set<Branch>().AsNoTracking() on w.BranchId equals b.Id
            join p in _db.Set<Product>().AsNoTracking() on w.ProductId equals p.Id
            select new { w, s, b, p };

        if (request.MissingSerialsOnly)
        {
            query = query.Where(x =>
                x.w.SerialStatus == SerialRegistrationStatus.AwaitingRegistration ||
                (x.w.SerialStatus != SerialRegistrationStatus.Voided
                    && x.w.WarrantyStatus == WarrantyStatus.PendingSerial
                    && string.IsNullOrEmpty(x.w.SerialNumber)));
        }
        else if (!string.IsNullOrWhiteSpace(request.SerialStatus))
        {
            var status = request.SerialStatus.Trim();
            query = query.Where(x => x.w.SerialStatus == status);
        }

        if (!string.IsNullOrWhiteSpace(request.WarrantyStatus))
        {
            var wStatus = request.WarrantyStatus.Trim();
            query = query.Where(x => x.w.WarrantyStatus == wStatus);
        }

        if (request.BranchId.HasValue)
            query = query.Where(x => x.w.BranchId == request.BranchId.Value);

        if (request.CustomerId.HasValue)
            query = query.Where(x => x.w.CustomerId == request.CustomerId.Value);

        if (request.SaleId.HasValue)
            query = query.Where(x => x.w.SaleId == request.SaleId.Value);

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim().ToLower();
            query = query.Where(x =>
                x.s.InvoiceNumber.ToLower().Contains(term) ||
                x.p.Name.ToLower().Contains(term) ||
                (x.w.CustomerNameSnapshot != null && x.w.CustomerNameSnapshot.ToLower().Contains(term)) ||
                (x.w.SerialNumber != null && x.w.SerialNumber.ToLower().Contains(term)));
        }

        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize is < 1 or > 200 ? 50 : request.PageSize;

        var totalCount = await query.CountAsync(ct);

        var items = await query
            .OrderByDescending(x => x.s.SaleDate)
            .ThenBy(x => x.w.UnitIndex)
            .ThenBy(x => x.w.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new WarrantyRegistrationDto(
                x.w.Id,
                x.w.BranchId,
                x.b.Name,
                x.w.SaleId,
                x.s.InvoiceNumber,
                x.s.SaleDate,
                x.w.SaleItemId,
                x.w.UnitIndex,
                x.w.ProductId,
                x.p.Name,
                x.w.ProductVariantId,
                x.w.CustomerId,
                x.w.CustomerNameSnapshot,
                x.w.InventoryImeiId,
                x.w.SerialNumber,
                x.w.SerialStatus,
                x.w.WarrantyStatus,
                x.w.WarrantyMonths,
                x.w.RequiresSerialForWarranty,
                x.w.WarrantyStartDate,
                x.w.WarrantyEndDate,
                x.w.SerialRegisteredByUserId,
                x.w.SerialRegisteredAt,
                x.w.WarrantyActivatedByUserId,
                x.w.WarrantyActivatedAt,
                x.w.LastUpdatedByUserId,
                x.w.LastUpdatedAt))
            .ToListAsync(ct);

        return new PagedResult<WarrantyRegistrationDto>(items, totalCount, page, pageSize);
    }
}
