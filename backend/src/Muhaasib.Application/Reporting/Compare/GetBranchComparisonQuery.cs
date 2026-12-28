using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Reporting.Compare;

public record GetBranchComparisonQuery(DateOnly Date) : IRequest<BranchComparisonDto>, IReportingRequest;

public record BranchRowDto(
    Guid BranchId,
    string BranchName,
    decimal Revenue,
    int InvoiceCount,
    decimal Profit);

public record BranchComparisonDto(
    IReadOnlyList<BranchRowDto> Branches,
    BranchRowDto Consolidated);

public class GetBranchComparisonHandler : IRequestHandler<GetBranchComparisonQuery, BranchComparisonDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;

    public GetBranchComparisonHandler(
        IReportingDbContext db,
        IAccessScope scope,
        IBusinessClock clock)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
    }

    public async Task<BranchComparisonDto> Handle(GetBranchComparisonQuery request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        var canViewProfit = await ReportAggregationHelpers.HasLiveOwnerOrPermissionAsync(
            _db, _scope.TenantId, _scope.UserId, PermissionCatalog.ReportsProfitView, ct);

        var tenant = await _db.Set<Tenant>()
            .Where(t => t.Id == _scope.TenantId)
            .Select(t => new { t.Timezone })
            .FirstOrDefaultAsync(ct);

        var timezoneId = tenant?.Timezone ?? "Asia/Kolkata";
        if (!string.Equals(timezoneId, "Asia/Kolkata", StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainValidationException(
                "unsupported_timezone",
                $"Tenant timezone '{timezoneId}' is not supported. Only 'Asia/Kolkata' is currently supported.");
        }

        var (startUtc, endUtc) = _clock.GetUtcDayWindow(request.Date);

        // 1. Determine branches accessible to caller
        var branchesQuery = _db.Set<Branch>().AsNoTracking()
            .Where(b => b.TenantId == _scope.TenantId);

        if (!_scope.AllBranches)
        {
            branchesQuery = branchesQuery.Where(b => _scope.BranchIds.Contains(b.Id));
        }

        var branches = await branchesQuery.OrderBy(b => b.Name).ToListAsync(ct);
        var accessibleBranchIds = branches.Select(b => b.Id).ToHashSet();

        // 2. Query Active TaxInvoices on Date for accessible branches
        var salesQuery = _db.Set<Sale>().AsNoTracking()
            .Where(s => InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType)
                     && s.Status == SaleStatus.Active
                     && s.Status != SaleStatus.Voided
                     && s.Status != SaleStatus.Refunded
                     && s.SaleDate >= startUtc
                     && s.SaleDate < endUtc
                     && accessibleBranchIds.Contains(s.BranchId));

        var sales = await salesQuery.ToListAsync(ct);
        var saleIds = sales.Select(s => s.Id).ToList();

        var lines = await _db.Set<SaleItem>().AsNoTracking()
            .Where(si => saleIds.Contains(si.SaleId))
            .ToListAsync(ct);

        // 3. Group data per branch and compute metrics using ReportAggregationHelpers
        var salesByBranch = sales.GroupBy(s => s.BranchId).ToDictionary(g => g.Key, g => g.ToList());
        var linesBySaleId = lines.GroupBy(l => l.SaleId).ToDictionary(g => g.Key, g => g.ToList());

        var branchRows = new List<BranchRowDto>(branches.Count);
        foreach (var b in branches)
        {
            salesByBranch.TryGetValue(b.Id, out var bSales);
            bSales ??= new List<Sale>();

            var bLines = bSales.SelectMany(s => linesBySaleId.TryGetValue(s.Id, out var sl) ? sl : Enumerable.Empty<SaleItem>()).ToList();

            var metrics = ReportAggregationHelpers.ComputeSalesMetrics(bSales, bLines);

            branchRows.Add(new BranchRowDto(
                BranchId: b.Id,
                BranchName: b.Name,
                Revenue: metrics.Revenue,
                InvoiceCount: metrics.InvoiceCount,
                Profit: canViewProfit ? metrics.Profit : 0m));
        }

        // 4. Consolidated row: sum of all visible branches
        decimal totalRevenue = branchRows.Sum(r => r.Revenue);
        int totalInvoiceCount = branchRows.Sum(r => r.InvoiceCount);
        decimal totalProfit = branchRows.Sum(r => r.Profit);

        // Documented single-branch behavior:
        // When scoped to a single branch, Consolidated row values are identical to that single visible branch row.
        var consolidatedRow = new BranchRowDto(
            BranchId: branches.Count == 1 ? branches[0].Id : Guid.Empty,
            BranchName: branches.Count == 1 ? branches[0].Name : "Consolidated",
            Revenue: totalRevenue,
            InvoiceCount: totalInvoiceCount,
            Profit: totalProfit);

        return new BranchComparisonDto(branchRows, consolidatedRow);
    }
}
