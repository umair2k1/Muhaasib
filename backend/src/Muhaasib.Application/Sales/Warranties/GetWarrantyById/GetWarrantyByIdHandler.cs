using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Sales.Warranties.GetWarrantyById;

public class GetWarrantyByIdHandler : IRequestHandler<GetWarrantyByIdQuery, WarrantyRegistrationDto>
{
    private readonly IAppDbContext _db;

    public GetWarrantyByIdHandler(IAppDbContext db) => _db = db;

    public Task<WarrantyRegistrationDto> Handle(GetWarrantyByIdQuery request, CancellationToken ct) =>
        ReadByIdAsync(_db, request.Id, ct);

    public static async Task<WarrantyRegistrationDto> ReadByIdAsync(IAppDbContext db, Guid id, CancellationToken ct)
    {
        var dto = await (
            from w in db.Set<WarrantyRegistration>().AsNoTracking()
            join s in db.Set<Sale>().AsNoTracking() on w.SaleId equals s.Id
            join b in db.Set<Branch>().AsNoTracking() on w.BranchId equals b.Id
            join p in db.Set<Product>().AsNoTracking() on w.ProductId equals p.Id
            where w.Id == id
            select new WarrantyRegistrationDto(
                w.Id,
                w.BranchId,
                b.Name,
                w.SaleId,
                s.InvoiceNumber,
                s.SaleDate,
                w.SaleItemId,
                w.UnitIndex,
                w.ProductId,
                p.Name,
                w.ProductVariantId,
                w.CustomerId,
                w.CustomerNameSnapshot,
                w.InventoryImeiId,
                w.SerialNumber,
                w.SerialStatus,
                w.WarrantyStatus,
                w.WarrantyMonths,
                w.RequiresSerialForWarranty,
                w.WarrantyStartDate,
                w.WarrantyEndDate,
                w.SerialRegisteredByUserId,
                w.SerialRegisteredAt,
                w.WarrantyActivatedByUserId,
                w.WarrantyActivatedAt,
                w.LastUpdatedByUserId,
                w.LastUpdatedAt))
            .FirstOrDefaultAsync(ct);

        return dto ?? throw new DomainException("warranty_registration_not_found",
            $"Warranty registration '{id}' was not found.");
    }
}
