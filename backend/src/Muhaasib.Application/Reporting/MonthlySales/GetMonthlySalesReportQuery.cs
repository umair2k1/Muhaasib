using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Cash;
using Muhaasib.Application.Reporting.DailySales;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Reporting.MonthlySales;

/// <summary>
/// Monthly sales report (requirements §14.1, §14.2) reconciled against daily sales for the same period,
/// both per shop and consolidated. Savings deposits remain separated from sales revenue and payments.
/// </summary>
public record GetMonthlySalesReportQuery(int Year, int Month, Guid[]? BranchIds = null)
    : IRequest<MonthlySalesReportDto>, IReportingRequest;

public class GetMonthlySalesReportValidator : AbstractValidator<GetMonthlySalesReportQuery>
{
    public GetMonthlySalesReportValidator()
    {
        RuleFor(x => x.Year)
            .InclusiveBetween(2000, 2100)
            .WithMessage("Year must be between 2000 and 2100.");
        RuleFor(x => x.Month)
            .InclusiveBetween(1, 12)
            .WithMessage("Month must be between 1 and 12.");
    }
}

public record MonthlyBranchSalesDto(
    Guid BranchId,
    string BranchName,
    SalesSummaryDto Sales,
    PaymentBreakdownDto Payments,
    decimal CollectedAmount,
    decimal OutstandingAmount,
    decimal SavingsDepositsCollected);

public record MonthlyProductSalesDto(
    Guid? ProductId,
    string ItemName,
    string Category,
    decimal QtySold,
    decimal Revenue,
    decimal Cost,
    decimal Profit,
    decimal GstCollected);

public record DailySalesTotalDto(
    DateOnly Date,
    SalesSummaryDto Sales,
    PaymentBreakdownDto Payments,
    decimal CollectedAmount,
    decimal OutstandingAmount,
    decimal SavingsDepositsCollected);

public record MonthlySalesReportDto(
    int Year,
    int Month,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    SalesSummaryDto Sales,
    PaymentBreakdownDto Payments,
    decimal CollectedAmount,
    decimal OutstandingAmount,
    decimal SavingsDepositsCollected,
    IReadOnlyList<MonthlyBranchSalesDto> ByBranch,
    IReadOnlyList<CategorySalesDto> ByCategory,
    IReadOnlyList<MonthlyProductSalesDto> ByProduct,
    IReadOnlyList<DailySalesTotalDto> DailyBreakdown);

public class GetMonthlySalesReportHandler : IRequestHandler<GetMonthlySalesReportQuery, MonthlySalesReportDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetMonthlySalesReportHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<MonthlySalesReportDto> Handle(GetMonthlySalesReportQuery request, CancellationToken ct)
    {
        var tz = await ReportAggregationHelpers.ResolveTenantTimeZoneAsync(_db, _scope.TenantId, ct);

        var periodStart = new DateOnly(request.Year, request.Month, 1);
        var periodEnd = periodStart.AddMonths(1).AddDays(-1);
        var nextMonth = periodStart.AddMonths(1);
        var (startUtc, endUtc) = ReportAggregationHelpers.GetUtcDateRange(periodStart, periodEnd, tz);

        var branchesQuery = _db.Set<Branch>().AsNoTracking()
            .Where(b => b.TenantId == _scope.TenantId);

        if (!_scope.AllBranches)
        {
            branchesQuery = branchesQuery.Where(b => _scope.BranchIds.Contains(b.Id));
        }

        if (request.BranchIds is { Length: > 0 })
        {
            var requestedSet = request.BranchIds.ToHashSet();
            branchesQuery = branchesQuery.Where(b => requestedSet.Contains(b.Id));
        }

        var branches = await branchesQuery
            .OrderBy(b => b.Name)
            .ThenBy(b => b.Id)
            .Select(b => new { b.Id, b.Name })
            .ToListAsync(ct);

        var branchIds = branches.Select(b => b.Id).ToHashSet();

        // 1. Active TaxInvoices inside the IST calendar month (exact match to GetDailySalesReportHandler).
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
        var saleDateById = sales.ToDictionary(
            s => s.Id,
            s => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(s.SaleDate, tz).DateTime));

        var lines = saleIds.Count == 0
            ? new List<SaleItem>()
            : await _db.Set<SaleItem>().AsNoTracking()
                .Where(si => saleIds.Contains(si.SaleId))
                .ToListAsync(ct);

        var linesBySaleId = lines.GroupBy(l => l.SaleId).ToDictionary(g => g.Key, g => g.ToList());

        // 2. Customer payments recorded during the month (regardless of original sale date).
        var payments = branchIds.Count == 0
            ? new List<PaymentRow>()
            : await (from cp in _db.Set<CustomerPayment>().AsNoTracking()
                     join s in _db.Set<Sale>().AsNoTracking() on cp.SaleId equals s.Id
                     where cp.PaymentDate >= periodStart
                        && cp.PaymentDate < nextMonth
                        && s.Status != SaleStatus.Voided
                        && branchIds.Contains(s.BranchId)
                     select new PaymentRow(s.BranchId, cp.PaymentDate, cp.SaleId, cp.Amount, cp.PaymentMode))
                .ToListAsync(ct);

        // 3. Account-level payments received during the month (explicit branch scoping for tenant-only RLS).
        var accountPayments = branchIds.Count == 0
            ? new List<AccountPaymentRow>()
            : await _db.Set<CustomerAccountPayment>()
                .AsNoTracking()
                .Where(ap => ap.PaymentDate >= periodStart
                          && ap.PaymentDate < nextMonth
                          && branchIds.Contains(ap.BranchId))
                .Select(ap => new AccountPaymentRow(ap.BranchId, ap.PaymentDate, ap.Amount, ap.PaymentMode))
                .ToListAsync(ct);

        // 4. Unreversed account-payment allocations for this month's sales (for outstanding calculation only).
        var allocatedBySaleId = new Dictionary<Guid, decimal>();
        if (saleIds.Count > 0)
        {
            var allocs = await _db.Set<CustomerPaymentAllocation>()
                .AsNoTracking()
                .Where(a => a.SaleId != null && saleIds.Contains(a.SaleId.Value))
                .Select(a => new { a.Id, SaleId = a.SaleId!.Value, a.Amount })
                .ToListAsync(ct);

            if (allocs.Count > 0)
            {
                var reversedIds = (await _db.Set<CustomerPaymentAllocationReversal>()
                    .AsNoTracking()
                    .Where(r => r.SaleId != null && saleIds.Contains(r.SaleId.Value))
                    .Select(r => r.CustomerPaymentAllocationId)
                    .ToListAsync(ct)).ToHashSet();

                foreach (var alloc in allocs)
                {
                    if (reversedIds.Contains(alloc.Id)) continue;
                    allocatedBySaleId[alloc.SaleId] = allocatedBySaleId.GetValueOrDefault(alloc.SaleId) + alloc.Amount;
                }
            }
        }

        // 5. Savings deposits kept strictly separate from sales revenue and sales payments (§8, §14.2).
        var savingsDeposits = branchIds.Count == 0
            ? new List<SavingsDepositRow>()
            : await _db.Set<CustomerSavingsLedgerEntry>()
                .AsNoTracking()
                .Where(e => e.EntryType == SavingsLedgerEntryType.Deposit
                         && e.EntryDate >= periodStart
                         && e.EntryDate < nextMonth
                         && e.BranchId.HasValue
                         && branchIds.Contains(e.BranchId.Value))
                .Select(e => new SavingsDepositRow(e.BranchId!.Value, e.EntryDate, e.Credit))
                .ToListAsync(ct);

        // Build exact per-(BranchId, Date) buckets so monthly totals equal sum(daily) both per-shop and consolidated.
        var salesByBranchDate = sales
            .GroupBy(s => (s.BranchId, Date: saleDateById[s.Id]))
            .ToDictionary(g => g.Key, g => g.ToList());

        var paymentsByBranchDate = payments
            .GroupBy(p => (p.BranchId, Date: p.PaymentDate))
            .ToDictionary(g => g.Key, g => g.ToList());

        var accountPaymentsByBranchDate = accountPayments
            .GroupBy(p => (p.BranchId, Date: p.PaymentDate))
            .ToDictionary(g => g.Key, g => g.ToList());

        var sameDayPaymentsByBranchDate = payments
            .Where(p => saleDateById.TryGetValue(p.SaleId, out var sd) && sd == p.PaymentDate)
            .GroupBy(p => (p.BranchId, Date: p.PaymentDate))
            .ToDictionary(g => g.Key, g => g.Sum(p => p.Amount));

        var savingsByBranchDate = savingsDeposits
            .GroupBy(s => (s.BranchId, Date: s.EntryDate))
            .ToDictionary(g => g.Key, g => g.Sum(s => s.Amount));

        var daysInMonth = DateTime.DaysInMonth(request.Year, request.Month);
        var dailyBranchStats = new Dictionary<(Guid BranchId, DateOnly Date), DailySalesTotalDto>();

        for (var day = 1; day <= daysInMonth; day++)
        {
            var date = new DateOnly(request.Year, request.Month, day);
            foreach (var branch in branches)
            {
                var key = (branch.Id, date);
                var daySales = salesByBranchDate.GetValueOrDefault(key) ?? new List<Sale>();
                var dayLines = daySales
                    .SelectMany(s => linesBySaleId.TryGetValue(s.Id, out var sl) ? sl : Enumerable.Empty<SaleItem>())
                    .ToList();

                var metrics = ReportAggregationHelpers.ComputeSalesMetrics(daySales, dayLines);
                var acc = new PaymentModeAccumulator();
                if (paymentsByBranchDate.TryGetValue(key, out var dayPayments))
                {
                    foreach (var p in dayPayments) acc.Add(p.PaymentMode, p.Amount);
                }
                if (accountPaymentsByBranchDate.TryGetValue(key, out var dayAcctPayments))
                {
                    foreach (var ap in dayAcctPayments) acc.Add(ap.PaymentMode, ap.Amount);
                }

                var paymentDto = acc.ToDto();
                var collectedForDaySales = sameDayPaymentsByBranchDate.GetValueOrDefault(key);
                var allocatedForDaySales = daySales.Sum(s => allocatedBySaleId.GetValueOrDefault(s.Id));
                var outstanding = Math.Max(0m, metrics.Revenue - collectedForDaySales - allocatedForDaySales);
                var daySavings = savingsByBranchDate.GetValueOrDefault(key);

                dailyBranchStats[key] = new DailySalesTotalDto(
                    Date: date,
                    Sales: new SalesSummaryDto(metrics.Revenue, metrics.BuyingCost, metrics.Profit, metrics.GstCollected, metrics.InvoiceCount, metrics.ItemsSold),
                    Payments: paymentDto,
                    CollectedAmount: paymentDto.Total,
                    OutstandingAmount: outstanding,
                    SavingsDepositsCollected: daySavings);
            }
        }

        // Per-shop rollups = exact sum over every day in the month for that shop.
        var byBranch = new List<MonthlyBranchSalesDto>(branches.Count);
        foreach (var branch in branches)
        {
            var rows = Enumerable.Range(1, daysInMonth)
                .Select(d => dailyBranchStats[(branch.Id, new DateOnly(request.Year, request.Month, d))])
                .ToList();

            var branchSales = SumSales(rows.Select(r => r.Sales));
            var branchPayments = SumPayments(rows.Select(r => r.Payments));
            byBranch.Add(new MonthlyBranchSalesDto(
                BranchId: branch.Id,
                BranchName: branch.Name,
                Sales: branchSales,
                Payments: branchPayments,
                CollectedAmount: branchPayments.Total,
                OutstandingAmount: rows.Sum(r => r.OutstandingAmount),
                SavingsDepositsCollected: rows.Sum(r => r.SavingsDepositsCollected)));
        }

        // Daily consolidated rollups = exact sum across all included branches for that day.
        var dailyBreakdown = new List<DailySalesTotalDto>(daysInMonth);
        for (var day = 1; day <= daysInMonth; day++)
        {
            var date = new DateOnly(request.Year, request.Month, day);
            var rows = branches.Select(b => dailyBranchStats[(b.Id, date)]).ToList();
            var daySales = SumSales(rows.Select(r => r.Sales));
            var dayPayments = SumPayments(rows.Select(r => r.Payments));
            dailyBreakdown.Add(new DailySalesTotalDto(
                Date: date,
                Sales: daySales,
                Payments: dayPayments,
                CollectedAmount: dayPayments.Total,
                OutstandingAmount: rows.Sum(r => r.OutstandingAmount),
                SavingsDepositsCollected: rows.Sum(r => r.SavingsDepositsCollected)));
        }

        // Consolidated totals = exact sum of per-branch (which also equals sum of dailyBreakdown).
        var consolidatedSales = SumSales(byBranch.Select(b => b.Sales));
        var consolidatedPayments = SumPayments(byBranch.Select(b => b.Payments));
        var consolidatedCollected = consolidatedPayments.Total;
        var consolidatedOutstanding = byBranch.Sum(b => b.OutstandingAmount);
        var consolidatedSavings = byBranch.Sum(b => b.SavingsDepositsCollected);

        // 6. Allocate invoice-level discounts proportionally across line items (preserving stored SaleItem snapshots).
        var allocatedLineRevenue = new Dictionary<Guid, decimal>(lines.Count);
        foreach (var sale in sales)
        {
            if (!linesBySaleId.TryGetValue(sale.Id, out var saleLines) || saleLines.Count == 0)
                continue;

            var lineGrossTotal = saleLines.Sum(l => l.Taxable + l.Cgst + l.Sgst + l.Igst);
            if (lineGrossTotal == sale.GrandTotal || lineGrossTotal <= 0m)
            {
                foreach (var l in saleLines)
                {
                    allocatedLineRevenue[l.Id] = l.Taxable + l.Cgst + l.Sgst + l.Igst;
                }
                continue;
            }

            var lastPositiveIndex = -1;
            for (var i = saleLines.Count - 1; i >= 0; i--)
            {
                if (saleLines[i].Taxable + saleLines[i].Cgst + saleLines[i].Sgst + saleLines[i].Igst > 0m)
                {
                    lastPositiveIndex = i;
                    break;
                }
            }

            var remaining = sale.GrandTotal;
            for (var i = 0; i < saleLines.Count; i++)
            {
                var line = saleLines[i];
                var gross = line.Taxable + line.Cgst + line.Sgst + line.Igst;
                if (gross <= 0m)
                {
                    allocatedLineRevenue[line.Id] = 0m;
                    continue;
                }

                var share = i == lastPositiveIndex
                    ? remaining
                    : decimal.Round(sale.GrandTotal * gross / lineGrossTotal, 2, MidpointRounding.AwayFromZero);
                allocatedLineRevenue[line.Id] = share;
                remaining -= share;
            }
        }

        // 7. Category breakdown (matching GetDailySalesReportHandler: all catalog + sold categories, with invoice discounts applied).
        var catalogCategories = await _db.Set<Product>()
            .AsNoTracking()
            .Select(p => p.Category ?? "Uncategorized")
            .Distinct()
            .ToListAsync(ct);

        var categoryGroups = lines
            .GroupBy(l => l.Category)
            .ToDictionary(
                g => g.Key,
                g => new
                {
                    Revenue = g.Sum(l => allocatedLineRevenue.GetValueOrDefault(l.Id, l.Taxable + l.Cgst + l.Sgst + l.Igst)),
                    ItemsSold = g.Where(l => !l.IsGift).Sum(l => l.Qty)
                });

        var byCategory = catalogCategories
            .Union(categoryGroups.Keys)
            .Distinct()
            .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
            .Select(cat => categoryGroups.TryGetValue(cat, out var stats)
                ? new CategorySalesDto(cat, stats.Revenue, stats.ItemsSold)
                : new CategorySalesDto(cat, 0m, 0))
            .ToList();

        // 8. Product breakdown with live cost/profit visibility checks (inventory:cost:view / reports:profit:view).
        var canViewProfit = await CashHelper.HasLiveOwnerOrPermissionAsync(
            _db, _scope.TenantId, _scope.UserId, PermissionCatalog.ReportsProfitView, ct);
        var canViewCost = canViewProfit || await CashHelper.HasLiveOwnerOrPermissionAsync(
            _db, _scope.TenantId, _scope.UserId, PermissionCatalog.InventoryCostView, ct);

        var byProduct = lines
            .GroupBy(l => new { l.ProductId, l.ItemName, l.Category })
            .Select(g =>
            {
                var revenue = g.Sum(l => allocatedLineRevenue.GetValueOrDefault(l.Id, l.Taxable + l.Cgst + l.Sgst + l.Igst));
                var cost = g.Where(l => !l.IsGift).Sum(l => l.Qty * (l.PurchasePriceSnapshot ?? 0m));
                var gst = g.Sum(l => l.Cgst + l.Sgst + l.Igst);
                var qty = g.Where(l => !l.IsGift).Sum(l => l.Qty);
                return new MonthlyProductSalesDto(
                    ProductId: g.Key.ProductId,
                    ItemName: g.Key.ItemName,
                    Category: g.Key.Category,
                    QtySold: qty,
                    Revenue: revenue,
                    Cost: canViewCost ? cost : 0m,
                    Profit: canViewProfit ? revenue - cost : 0m,
                    GstCollected: gst);
            })
            .OrderByDescending(p => p.Revenue)
            .ThenBy(p => p.ItemName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new MonthlySalesReportDto(
            Year: request.Year,
            Month: request.Month,
            PeriodStart: periodStart,
            PeriodEnd: periodEnd,
            Sales: consolidatedSales,
            Payments: consolidatedPayments,
            CollectedAmount: consolidatedCollected,
            OutstandingAmount: consolidatedOutstanding,
            SavingsDepositsCollected: consolidatedSavings,
            ByBranch: byBranch,
            ByCategory: byCategory,
            ByProduct: byProduct,
            DailyBreakdown: dailyBreakdown);
    }

    private static SalesSummaryDto SumSales(IEnumerable<SalesSummaryDto> rows)
    {
        decimal revenue = 0m, cost = 0m, profit = 0m, gst = 0m;
        int invoices = 0;
        decimal items = 0m;
        foreach (var r in rows)
        {
            revenue += r.Revenue;
            cost += r.BuyingCost;
            profit += r.Profit;
            gst += r.GstCollected;
            invoices += r.InvoiceCount;
            items += r.ItemsSold;
        }
        return new SalesSummaryDto(revenue, cost, profit, gst, invoices, items);
    }

    private static PaymentBreakdownDto SumPayments(IEnumerable<PaymentBreakdownDto> rows)
    {
        decimal cash = 0m, upi = 0m, debit = 0m, credit = 0m, other = 0m;
        foreach (var r in rows)
        {
            cash += r.Cash;
            upi += r.Upi;
            debit += r.DebitCard;
            credit += r.CreditCard;
            other += r.Other;
        }
        return new PaymentBreakdownDto(cash, upi, other, cash + upi + debit + credit + other, debit, credit);
    }

    private sealed record PaymentRow(Guid BranchId, DateOnly PaymentDate, Guid SaleId, decimal Amount, string PaymentMode);
    private sealed record AccountPaymentRow(Guid BranchId, DateOnly PaymentDate, decimal Amount, string PaymentMode);
    private sealed record SavingsDepositRow(Guid BranchId, DateOnly EntryDate, decimal Amount);
}
