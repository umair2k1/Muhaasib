using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.Discrepancies;

public record ListStockDiscrepanciesQuery(
    string? Status = null,
    Guid[]? BranchIds = null,
    Guid? ProductId = null,
    bool? IsOfflineSync = null,
    int Page = 1,
    int PageSize = 20)
    : IRequest<PagedResult<PendingStockDiscrepancyDto>>, IReportingRequest;

public class ListStockDiscrepanciesHandler
    : IRequestHandler<ListStockDiscrepanciesQuery, PagedResult<PendingStockDiscrepancyDto>>
{
    private readonly IReportingDbContext _db;

    public ListStockDiscrepanciesHandler(IReportingDbContext db)
    {
        _db = db;
    }

    public async Task<PagedResult<PendingStockDiscrepancyDto>> Handle(
        ListStockDiscrepanciesQuery request,
        CancellationToken ct)
    {
        var query = from d in _db.Set<PendingStockDiscrepancy>().AsNoTracking()
                    join p in _db.Set<Product>().AsNoTracking() on d.ProductId equals p.Id
                    select new { Discrepancy = d, ProductName = p.Name };

        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            var status = request.Status.Trim();
            query = query.Where(x => x.Discrepancy.Status == status);
        }

        if (request.BranchIds is { Length: > 0 })
        {
            query = query.Where(x => request.BranchIds.Contains(x.Discrepancy.BranchId));
        }

        if (request.ProductId.HasValue)
        {
            query = query.Where(x => x.Discrepancy.ProductId == request.ProductId.Value);
        }

        if (request.IsOfflineSync.HasValue)
        {
            query = query.Where(x => x.Discrepancy.IsOfflineSync == request.IsOfflineSync.Value);
        }

        var totalCount = await query.CountAsync(ct);
        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 20 : Math.Min(request.PageSize, 200);
        var offset = ((long)page - 1) * pageSize;

        if (offset >= totalCount || offset > int.MaxValue)
        {
            return new PagedResult<PendingStockDiscrepancyDto>(Array.Empty<PendingStockDiscrepancyDto>(), totalCount, page, pageSize);
        }

        var items = await query
            .OrderByDescending(x => x.Discrepancy.Status == StockDiscrepancyStatus.Pending)
            .ThenByDescending(x => x.Discrepancy.CreatedAt)
            .ThenBy(x => x.Discrepancy.Id)
            .Skip((int)offset)
            .Take(pageSize)
            .Select(x => new PendingStockDiscrepancyDto(
                x.Discrepancy.Id,
                x.Discrepancy.BranchId,
                x.Discrepancy.SaleId,
                x.Discrepancy.SaleItemId,
                x.Discrepancy.InvoiceNumber,
                x.Discrepancy.ProductId,
                x.ProductName,
                x.Discrepancy.ProductVariantId,
                x.Discrepancy.RequestedQty,
                x.Discrepancy.AvailableQtyBeforeSale,
                x.Discrepancy.ShortageQty,
                x.Discrepancy.UnitCost,
                x.Discrepancy.Status,
                x.Discrepancy.IsOfflineSync,
                x.Discrepancy.CreatedBy,
                x.Discrepancy.CreatedAt,
                x.Discrepancy.DeviceId,
                x.Discrepancy.OperationId,
                x.Discrepancy.ResolvedBy,
                x.Discrepancy.ResolvedAt,
                x.Discrepancy.ResolutionType,
                x.Discrepancy.ResolutionNotes,
                x.Discrepancy.AdjustmentQty,
                x.Discrepancy.AdjustmentReferenceId))
            .ToListAsync(ct);

        return new PagedResult<PendingStockDiscrepancyDto>(items, totalCount, page, pageSize);
    }
}
