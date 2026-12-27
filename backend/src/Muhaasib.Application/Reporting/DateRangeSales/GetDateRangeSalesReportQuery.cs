using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Cash;
using Muhaasib.Application.Reporting.DailySales;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Savings;

namespace Muhaasib.Application.Reporting.DateRangeSales;

/// <summary>
/// Arbitrary date-range sales report (requirements §14.2) supporting shop-wise, category,
/// and product/variant groupings while reconciling to Daily/Monthly Sales when unfiltered.
/// </summary>
public record GetDateRangeSalesReportQuery(
    DateOnly From,
    DateOnly To,
    Guid[]? BranchIds = null,
    string? Category = null,
    Guid? ProductId = null)
    : IRequest<DateRangeSalesReportDto>, IReportingRequest;

public class GetDateRangeSalesReportValidator : AbstractValidator<GetDateRangeSalesReportQuery>
{
    public GetDateRangeSalesReportValidator()
    {
        RuleFor(x => x.From)
            .LessThanOrEqualTo(x => x.To)
            .WithMessage("Start date must be on or before end date.");

        RuleFor(x => x.To)
            .LessThan(DateOnly.MaxValue)
            .WithMessage("End date must be earlier than 9999-12-31.");

        RuleFor(x => x)
            .Must(x => x.To.DayNumber - x.From.DayNumber < ReportAggregationHelpers.MaxRangeDays)
            .When(x => x.From <= x.To)
            .WithMessage($"Date range cannot exceed {ReportAggregationHelpers.MaxRangeDays} days.");

        RuleFor(x => x.Category)
            .Must(c => !c!.Contains('\0') && c.Trim().Length <= 100)
            .WithMessage("Category filter must be 100 characters or fewer and contain no NUL characters.")
            .When(x => !string.IsNullOrWhiteSpace(x.Category));
    }
}

public record DateRangeBranchSalesDto(
    Guid BranchId,
    string BranchName,
    SalesSummaryDto Sales,
    PaymentBreakdownDto Payments,
    decimal CollectedAmount,
    decimal OutstandingAmount,
    decimal SavingsDepositsCollected);

public record DateRangeProductVariantSalesDto(
    Guid? ProductId,
    Guid? ProductVariantId,
    string ItemName,
    string? VariantName,
    string? Sku,
    string Category,
    decimal QtySold,
    decimal LineDiscountAmount,
    decimal Revenue,
    decimal Cost,
    decimal Profit,
    decimal GstCollected);

public record DateRangeSalesReportDto(
    DateOnly From,
    DateOnly To,
    string? CategoryFilter,
    Guid? ProductIdFilter,
    bool IsLineFiltered,
    SalesSummaryDto Sales,
    PaymentBreakdownDto Payments,
    decimal CollectedAmount,
    decimal OutstandingAmount,
    decimal SavingsDepositsCollected,
    IReadOnlyList<DateRangeBranchSalesDto> ByBranch,
    IReadOnlyList<CategorySalesDto> ByCategory,
    IReadOnlyList<DateRangeProductVariantSalesDto> ByProductVariant);

public class GetDateRangeSalesReportHandler : IRequestHandler<GetDateRangeSalesReportQuery, DateRangeSalesReportDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetDateRangeSalesReportHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<DateRangeSalesReportDto> Handle(GetDateRangeSalesReportQuery request, CancellationToken ct)
    {
        var tz = await ReportAggregationHelpers.ResolveTenantTimeZoneAsync(_db, _scope.TenantId, ct);
        var (startUtc, endUtc) = ReportAggregationHelpers.GetUtcDateRange(request.From, request.To, tz);
        var endExclusiveDate = request.To.AddDays(1);

        var branches = await ReportAggregationHelpers.ResolveAuthorizedBranchesAsync(_db, _scope, request.BranchIds, ct);
        var branchIds = branches.Select(b => b.Id).ToHashSet();

        var normalizedCategory = string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim();
        var isLineFiltered = normalizedCategory is not null || request.ProductId.HasValue;

        var sales = branchIds.Count == 0
            ? new List<Sale>()
            : await _db.Set<Sale>().AsNoTracking()
                .Where(s => InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType)
                         && s.Status == SaleStatus.Active
                         && s.SaleDate >= startUtc
                         && s.SaleDate < endUtc
                         && branchIds.Contains(s.BranchId))
                .ToListAsync(ct);

        var saleIds = sales.Select(s => s.Id).ToList();
        var saleById = sales.ToDictionary(s => s.Id);

        // Load full lines first so invoice-level discount allocation is exact before any category/product filtering.
        var allLines = saleIds.Count == 0
            ? new List<SaleItem>()
            : await _db.Set<SaleItem>().AsNoTracking()
                .Where(si => saleIds.Contains(si.SaleId))
                .ToListAsync(ct);

        var linesBySaleId = allLines.GroupBy(l => l.SaleId).ToDictionary(g => g.Key, g => g.ToList());
        var allocatedLineTotals = ReportAggregationHelpers.AllocateInvoiceTotalsAcrossLines(sales, linesBySaleId);

        var filteredLines = allLines.AsEnumerable();
        if (normalizedCategory is not null)
        {
            filteredLines = filteredLines.Where(l =>
                string.Equals(l.Category, normalizedCategory, StringComparison.OrdinalIgnoreCase));
        }
        if (request.ProductId.HasValue)
        {
            filteredLines = filteredLines.Where(l => l.ProductId == request.ProductId.Value);
        }
        var lines = filteredLines.ToList();

        var canViewProfit = await CashHelper.HasLiveOwnerOrPermissionAsync(
            _db, _scope.TenantId, _scope.UserId, PermissionCatalog.ReportsProfitView, ct);
        var canViewCost = canViewProfit || await CashHelper.HasLiveOwnerOrPermissionAsync(
            _db, _scope.TenantId, _scope.UserId, PermissionCatalog.InventoryCostView, ct);

        // Resolve null-snapshot costs strictly as of SaleDate (never using current live InventoryCostPool).
        var datedFallbackCosts = await ReportAggregationHelpers.ResolveDatedFallbackUnitCostsAsync(
            _db,
            lines.Select(l => (l.Id, l.SaleId, saleById[l.SaleId].SaleDate, l.ProductId, l.ProductVariantId, l.IsGift, l.PurchasePriceSnapshot)),
            ct);

        decimal ResolveLineCost(SaleItem l)
        {
            if (l.IsGift) return 0m;
            if (l.PurchasePriceSnapshot.HasValue) return l.Qty * l.PurchasePriceSnapshot.Value;
            return l.Qty * datedFallbackCosts.GetValueOrDefault(l.Id, 0m);
        }

        // Load invoice-level payment and savings data only when line filters are absent
        // so payments/savings are never misattributed to a single product or category.
        var paymentsByBranch = new Dictionary<Guid, PaymentModeAccumulator>();
        var collectedForPeriodSalesByBranch = new Dictionary<Guid, decimal>();
        var allocatedForPeriodSalesByBranch = new Dictionary<Guid, decimal>();
        var savingsByBranch = new Dictionary<Guid, decimal>();

        if (!isLineFiltered && branchIds.Count > 0)
        {
            var payments = await (from cp in _db.Set<CustomerPayment>().AsNoTracking()
                                  join s in _db.Set<Sale>().AsNoTracking() on cp.SaleId equals s.Id
                                  where cp.PaymentDate >= request.From
                                     && cp.PaymentDate < endExclusiveDate
                                     && s.Status != SaleStatus.Voided
                                     && branchIds.Contains(s.BranchId)
                                  select new { s.BranchId, cp.SaleId, cp.Amount, cp.PaymentMode })
                .ToListAsync(ct);

            var saleDateById = sales.ToDictionary(
                s => s.Id,
                s => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(s.SaleDate, tz).DateTime));

            foreach (var p in payments)
            {
                if (!paymentsByBranch.TryGetValue(p.BranchId, out var acc))
                {
                    acc = new PaymentModeAccumulator();
                    paymentsByBranch[p.BranchId] = acc;
                }
                acc.Add(p.PaymentMode, p.Amount);

                if (saleDateById.ContainsKey(p.SaleId))
                {
                    collectedForPeriodSalesByBranch[p.BranchId] =
                        collectedForPeriodSalesByBranch.GetValueOrDefault(p.BranchId) + p.Amount;
                }
            }

            var accountPayments = await _db.Set<CustomerAccountPayment>().AsNoTracking()
                .Where(ap => ap.PaymentDate >= request.From
                          && ap.PaymentDate < endExclusiveDate
                          && branchIds.Contains(ap.BranchId))
                .Select(ap => new { ap.BranchId, ap.Amount, ap.PaymentMode })
                .ToListAsync(ct);

            foreach (var ap in accountPayments)
            {
                if (!paymentsByBranch.TryGetValue(ap.BranchId, out var acc))
                {
                    acc = new PaymentModeAccumulator();
                    paymentsByBranch[ap.BranchId] = acc;
                }
                acc.Add(ap.PaymentMode, ap.Amount);
            }

            if (saleIds.Count > 0)
            {
                var allocs = await _db.Set<CustomerPaymentAllocation>().AsNoTracking()
                    .Where(a => a.SaleId != null && saleIds.Contains(a.SaleId.Value))
                    .Select(a => new { a.Id, SaleId = a.SaleId!.Value, a.Amount })
                    .ToListAsync(ct);

                if (allocs.Count > 0)
                {
                    var reversedIds = (await _db.Set<CustomerPaymentAllocationReversal>().AsNoTracking()
                        .Where(r => r.SaleId != null && saleIds.Contains(r.SaleId.Value))
                        .Select(r => r.CustomerPaymentAllocationId)
                        .ToListAsync(ct)).ToHashSet();

                    foreach (var alloc in allocs)
                    {
                        if (reversedIds.Contains(alloc.Id)) continue;
                        var bId = saleById[alloc.SaleId].BranchId;
                        allocatedForPeriodSalesByBranch[bId] =
                            allocatedForPeriodSalesByBranch.GetValueOrDefault(bId) + alloc.Amount;
                    }
                }
            }

            savingsByBranch = await _db.Set<CustomerSavingsLedgerEntry>().AsNoTracking()
                .Where(e => e.EntryType == SavingsLedgerEntryType.Deposit
                         && e.EntryDate >= request.From
                         && e.EntryDate < endExclusiveDate
                         && e.BranchId.HasValue
                         && branchIds.Contains(e.BranchId.Value))
                .GroupBy(e => e.BranchId!.Value)
                .ToDictionaryAsync(g => g.Key, g => g.Sum(e => e.Credit), ct);
        }

        var salesByBranch = sales.GroupBy(s => s.BranchId).ToDictionary(g => g.Key, g => g.ToList());
        var filteredLinesByBranch = lines
            .GroupBy(l => saleById[l.SaleId].BranchId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var exchangeCreditByBranch = sales
            .GroupBy(s => s.BranchId)
            .ToDictionary(g => g.Key, g => g.Sum(s => s.ExchangeCreditApplied));

        var byBranch = new List<DateRangeBranchSalesDto>(branches.Count);
        foreach (var branch in branches)
        {
            var bSales = salesByBranch.GetValueOrDefault(branch.Id) ?? new List<Sale>();
            var bLines = filteredLinesByBranch.GetValueOrDefault(branch.Id) ?? new List<SaleItem>();

            decimal bRevenue = isLineFiltered
                ? bLines.Sum(l => allocatedLineTotals.TryGetValue(l.Id, out var t) ? t.Revenue : l.Taxable + l.Cgst + l.Sgst + l.Igst)
                : bSales.Sum(s => s.GrandTotal);
            decimal bCost = bLines.Sum(ResolveLineCost);
            decimal bGst = isLineFiltered
                ? bLines.Sum(l => allocatedLineTotals.TryGetValue(l.Id, out var t) ? t.Gst : l.Cgst + l.Sgst + l.Igst)
                : bSales.Sum(s => s.TotalCgst + s.TotalSgst + s.TotalIgst);
            int bInvoices = isLineFiltered
                ? bLines.Select(l => l.SaleId).Distinct().Count()
                : bSales.Count;
            decimal bItems = bLines.Where(l => !l.IsGift).Sum(l => l.Qty);

            var salesSummary = new SalesSummaryDto(
                Revenue: bRevenue,
                BuyingCost: canViewCost ? bCost : 0m,
                Profit: canViewProfit ? bRevenue - bCost : 0m,
                GstCollected: bGst,
                InvoiceCount: bInvoices,
                ItemsSold: bItems);

            var paymentDto = paymentsByBranch.TryGetValue(branch.Id, out var acc)
                ? acc.ToDto()
                : new PaymentBreakdownDto(0m, 0m, 0m, 0m, 0m, 0m);

            var outstanding = isLineFiltered
                ? 0m
                : Math.Max(0m,
                    bRevenue
                    - collectedForPeriodSalesByBranch.GetValueOrDefault(branch.Id)
                    - allocatedForPeriodSalesByBranch.GetValueOrDefault(branch.Id)
                    - exchangeCreditByBranch.GetValueOrDefault(branch.Id));

            byBranch.Add(new DateRangeBranchSalesDto(
                BranchId: branch.Id,
                BranchName: branch.Name,
                Sales: salesSummary,
                Payments: paymentDto,
                CollectedAmount: paymentDto.Total,
                OutstandingAmount: outstanding,
                SavingsDepositsCollected: savingsByBranch.GetValueOrDefault(branch.Id)));
        }

        var consolidatedSales = ReportAggregationHelpers.SumSalesSummaries(byBranch.Select(b => b.Sales));
        var consolidatedPayments = ReportAggregationHelpers.SumPaymentBreakdowns(byBranch.Select(b => b.Payments));
        var consolidatedOutstanding = byBranch.Sum(b => b.OutstandingAmount);
        var consolidatedSavings = byBranch.Sum(b => b.SavingsDepositsCollected);

        var categoryGroups = lines
            .GroupBy(l => l.Category)
            .ToDictionary(
                g => g.Key,
                g => new
                {
                    Revenue = g.Sum(l => allocatedLineTotals.TryGetValue(l.Id, out var t) ? t.Revenue : l.Taxable + l.Cgst + l.Sgst + l.Igst),
                    ItemsSold = g.Where(l => !l.IsGift).Sum(l => l.Qty)
                });

        List<string> allCategoryNames;
        if (isLineFiltered)
        {
            allCategoryNames = categoryGroups.Keys.OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
        }
        else
        {
            var catalogCategories = await _db.Set<Product>().AsNoTracking()
                .Select(p => p.Category ?? "Uncategorized")
                .Distinct()
                .ToListAsync(ct);

            allCategoryNames = catalogCategories
                .Union(categoryGroups.Keys)
                .Distinct()
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        var byCategory = allCategoryNames
            .Select(cat => categoryGroups.TryGetValue(cat, out var stats)
                ? new CategorySalesDto(cat, stats.Revenue, stats.ItemsSold)
                : new CategorySalesDto(cat, 0m, 0))
            .ToList();

        var variantIds = lines
            .Where(l => l.ProductVariantId.HasValue)
            .Select(l => l.ProductVariantId!.Value)
            .Distinct()
            .ToList();

        var variantInfo = variantIds.Count == 0
            ? new Dictionary<Guid, VariantInfo>()
            : await _db.Set<ProductVariant>().AsNoTracking()
                .Where(v => variantIds.Contains(v.Id))
                .ToDictionaryAsync(v => v.Id, v => new VariantInfo(v.Name, v.Sku), ct);

        var byProductVariant = lines
            .GroupBy(l => new { l.ProductId, l.ProductVariantId, l.ItemName, l.Category })
            .Select(g =>
            {
                var revenue = g.Sum(l => allocatedLineTotals.TryGetValue(l.Id, out var t) ? t.Revenue : l.Taxable + l.Cgst + l.Sgst + l.Igst);
                var cost = g.Sum(ResolveLineCost);
                var gst = g.Sum(l => allocatedLineTotals.TryGetValue(l.Id, out var t) ? t.Gst : l.Cgst + l.Sgst + l.Igst);
                var qty = g.Where(l => !l.IsGift).Sum(l => l.Qty);
                var lineDiscount = g.Sum(l => l.DiscountAmount);
                var vi = g.Key.ProductVariantId.HasValue && variantInfo.TryGetValue(g.Key.ProductVariantId.Value, out var found)
                    ? found
                    : null;

                return new DateRangeProductVariantSalesDto(
                    ProductId: g.Key.ProductId,
                    ProductVariantId: g.Key.ProductVariantId,
                    ItemName: g.Key.ItemName,
                    VariantName: vi?.Name,
                    Sku: vi?.Sku,
                    Category: g.Key.Category,
                    QtySold: qty,
                    LineDiscountAmount: lineDiscount,
                    Revenue: revenue,
                    Cost: canViewCost ? cost : 0m,
                    Profit: canViewProfit ? revenue - cost : 0m,
                    GstCollected: gst);
            })
            .OrderByDescending(p => p.Revenue)
            .ThenBy(p => p.ItemName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.VariantName ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new DateRangeSalesReportDto(
            From: request.From,
            To: request.To,
            CategoryFilter: normalizedCategory,
            ProductIdFilter: request.ProductId,
            IsLineFiltered: isLineFiltered,
            Sales: consolidatedSales,
            Payments: consolidatedPayments,
            CollectedAmount: consolidatedPayments.Total,
            OutstandingAmount: consolidatedOutstanding,
            SavingsDepositsCollected: consolidatedSavings,
            ByBranch: byBranch,
            ByCategory: byCategory,
            ByProductVariant: byProductVariant);
    }

    private sealed record VariantInfo(string Name, string Sku);
}
