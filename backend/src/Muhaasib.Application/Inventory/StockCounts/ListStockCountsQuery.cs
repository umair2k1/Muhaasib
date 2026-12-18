using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.StockCounts;

public record ListStockCountsQuery(
    string? Status = null,
    Guid[]? BranchIds = null,
    int Page = 1,
    int PageSize = 20)
    : IRequest<PagedResult<StockCountSummaryDto>>, IReportingRequest;

public class ListStockCountsHandler : IRequestHandler<ListStockCountsQuery, PagedResult<StockCountSummaryDto>>
{
    private readonly IReportingDbContext _db;

    public ListStockCountsHandler(IReportingDbContext db)
    {
        _db = db;
    }

    public async Task<PagedResult<StockCountSummaryDto>> Handle(ListStockCountsQuery request, CancellationToken ct)
    {
        var query = _db.Set<StockCountSession>()
            .AsNoTracking()
            .Include(s => s.Lines)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            query = query.Where(s => s.Status == request.Status);
        }

        if (request.BranchIds is { Length: > 0 })
        {
            query = query.Where(s => request.BranchIds.Contains(s.BranchId));
        }

        var totalCount = await query.CountAsync(ct);
        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 20 : request.PageSize;

        var sessions = await query
            .OrderByDescending(s => s.CreatedAt)
            .ThenBy(s => s.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var items = sessions.Select(s =>
        {
            var summary = StockCountProjection.ComputeSummary(s.Lines);
            return new StockCountSummaryDto(
                s.Id,
                s.BranchId,
                s.CountNumber,
                s.Status,
                s.Notes,
                s.CreatedAt,
                s.ReconciledAt,
                s.CancelledAt,
                summary.TotalLines,
                summary.SurplusLines + summary.ShortageLines,
                summary.NetVarianceQty,
                summary.TotalVarianceValue);
        }).ToList();

        return new PagedResult<StockCountSummaryDto>(items, totalCount, page, pageSize);
    }
}
