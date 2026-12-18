using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.Discrepancies;

public record GetStockDiscrepancyByIdQuery(Guid DiscrepancyId)
    : IRequest<PendingStockDiscrepancyDto>, IReportingRequest;

public class GetStockDiscrepancyByIdHandler
    : IRequestHandler<GetStockDiscrepancyByIdQuery, PendingStockDiscrepancyDto>
{
    private readonly IReportingDbContext _db;

    public GetStockDiscrepancyByIdHandler(IReportingDbContext db)
    {
        _db = db;
    }

    public async Task<PendingStockDiscrepancyDto> Handle(
        GetStockDiscrepancyByIdQuery request,
        CancellationToken ct)
    {
        var row = await (
            from d in _db.Set<PendingStockDiscrepancy>().AsNoTracking()
            join p in _db.Set<Product>().AsNoTracking() on d.ProductId equals p.Id
            where d.Id == request.DiscrepancyId
            select new PendingStockDiscrepancyDto(
                d.Id,
                d.BranchId,
                d.SaleId,
                d.SaleItemId,
                d.InvoiceNumber,
                d.ProductId,
                p.Name,
                d.ProductVariantId,
                d.RequestedQty,
                d.AvailableQtyBeforeSale,
                d.ShortageQty,
                d.UnitCost,
                d.Status,
                d.IsOfflineSync,
                d.CreatedBy,
                d.CreatedAt,
                d.DeviceId,
                d.OperationId,
                d.ResolvedBy,
                d.ResolvedAt,
                d.ResolutionType,
                d.ResolutionNotes,
                d.AdjustmentQty,
                d.AdjustmentReferenceId)
        ).FirstOrDefaultAsync(ct);

        if (row is null)
            throw new DomainValidationException("discrepancy_not_found", "Pending stock discrepancy not found.");

        return row;
    }
}
