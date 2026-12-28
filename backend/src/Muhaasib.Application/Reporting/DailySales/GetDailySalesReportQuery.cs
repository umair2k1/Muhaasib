using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Reporting.DailySales;

public record GetDailySalesReportQuery(DateOnly Date, Guid[]? BranchIds = null)
    : IRequest<DailySalesReportDto>, IReportingRequest;

public record SalesSummaryDto(
    decimal Revenue,
    decimal BuyingCost,
    decimal Profit,
    decimal GstCollected,
    int InvoiceCount,
    decimal ItemsSold);

public record InventorySummaryDto(
    decimal TotalStockVolume,
    decimal StockWorthAtCost,
    decimal RetailValuation,
    int LowStockCount,
    int OutOfStockCount);

public record PaymentBreakdownDto(
    decimal Cash,
    decimal Upi,
    decimal Other,
    decimal Total,
    decimal DebitCard = 0m,
    decimal CreditCard = 0m);

public record CategorySalesDto(
    string Category,
    decimal Revenue,
    decimal ItemsSold);

public record ItemizedSaleLineDto(
    string InvoiceNumber,
    DateOnly Date,
    string CustomerName,
    string ItemName,
    decimal Qty,
    decimal SellingValue,
    decimal CostValue,
    decimal Gst,
    string? Imei,
    string? PaymentMode);

public record LowStockAlertDto(
    Guid BranchId,
    Guid ProductId,
    Guid? ProductVariantId,
    string ProductName,
    decimal StockQty,
    decimal LowStockThreshold,
    string StockStatus);

public record PendingStockDiscrepancySummaryDto(
    Guid DiscrepancyId,
    Guid BranchId,
    Guid SaleId,
    string InvoiceNumber,
    Guid ProductId,
    Guid? ProductVariantId,
    string ProductName,
    decimal RequestedQty,
    decimal AvailableQtyBeforeSale,
    decimal ShortageQty,
    bool IsOfflineSync,
    DateTimeOffset CreatedAt,
    Guid CreatedBy,
    string? DeviceId);

public record DailySalesReportDto(
    DateOnly Date,
    SalesSummaryDto Sales,
    InventorySummaryDto Inventory,
    PaymentBreakdownDto Payments,
    IReadOnlyList<CategorySalesDto> ByCategory,
    IReadOnlyList<ItemizedSaleLineDto> ItemizedLog,
    decimal CollectedAmount,
    decimal OutstandingAmount,
    IReadOnlyList<LowStockAlertDto>? LowStockAlerts = null,
    int PendingStockDiscrepancyCount = 0,
    IReadOnlyList<PendingStockDiscrepancySummaryDto>? PendingStockDiscrepancies = null,
    decimal SavingsDepositsCollected = 0m);

public class GetDailySalesReportHandler : IRequestHandler<GetDailySalesReportQuery, DailySalesReportDto>
{
    private readonly IReportingDbContext _db;
    private readonly IAccessScope _scope;

    public GetDailySalesReportHandler(IReportingDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<DailySalesReportDto> Handle(GetDailySalesReportQuery request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        var canViewProfit = await ReportAggregationHelpers.HasLiveOwnerOrPermissionAsync(
            _db, _scope.TenantId, _scope.UserId, PermissionCatalog.ReportsProfitView, ct);
        var canViewCost = await ReportAggregationHelpers.HasLiveOwnerOrPermissionAsync(
            _db, _scope.TenantId, _scope.UserId, PermissionCatalog.InventoryCostView, ct);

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

        var tz = ResolveTimeZone("Asia/Kolkata");

        // Compute start and end of requested Date in tenant's timezone (converted to UTC for DB queries)
        var startLocal = request.Date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var startOffset = tz.GetUtcOffset(startLocal);
        var startUtc = new DateTimeOffset(startLocal, startOffset).ToUniversalTime();

        var endLocal = request.Date.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var endOffset = tz.GetUtcOffset(endLocal);
        var endUtc = new DateTimeOffset(endLocal, endOffset).ToUniversalTime();

        // 1. Sales on Date (Active TaxInvoices only, excluding Voided, Refunded, and Estimates)
        var salesQuery = _db.Set<Sale>().AsNoTracking()
            .Where(s => InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType)
                     && s.Status == SaleStatus.Active
                     && s.Status != SaleStatus.Voided
                     && s.Status != SaleStatus.Refunded
                     && s.SaleDate >= startUtc
                     && s.SaleDate < endUtc);

        if (request.BranchIds != null && request.BranchIds.Length > 0)
        {
            salesQuery = salesQuery.Where(s => request.BranchIds.Contains(s.BranchId));
        }

        var sales = await salesQuery.ToListAsync(ct);
        var saleIds = sales.Select(s => s.Id).ToList();

        var linesQuery = _db.Set<SaleItem>().AsNoTracking()
            .Where(si => saleIds.Contains(si.SaleId));

        var lines = await linesQuery.ToListAsync(ct);

        var metrics = ReportAggregationHelpers.ComputeSalesMetrics(sales, lines);
        decimal revenue = metrics.Revenue;
        var salesSummary = new SalesSummaryDto(
            metrics.Revenue,
            canViewCost ? metrics.BuyingCost : 0m,
            canViewProfit ? metrics.Profit : 0m,
            metrics.GstCollected,
            metrics.InvoiceCount,
            metrics.ItemsSold);

        // 2. Inventory Summary (as of report run-time)
        var invQuery = from bi in _db.Set<BranchInventory>().AsNoTracking()
                       join p in _db.Set<Product>().AsNoTracking() on bi.ProductId equals p.Id
                       select new
                       {
                           bi.BranchId,
                           bi.ProductId,
                           bi.ProductVariantId,
                           ProductName = p.Name,
                           p.Category,
                           bi.StockQty,
                           bi.CostPrice,
                           bi.SellPriceOverride,
                           ProductSellPrice = p.SellPrice,
                           bi.LowStockThreshold
                       };

        if (request.BranchIds != null && request.BranchIds.Length > 0)
        {
            invQuery = invQuery.Where(x => request.BranchIds.Contains(x.BranchId));
        }

        var invRows = await invQuery.ToListAsync(ct);

        var costPools = await _db.Set<InventoryCostPool>()
            .AsNoTracking()
            .Select(cp => new { cp.ProductId, cp.ProductVariantId, cp.AverageUnitCost })
            .ToListAsync(ct);

        var poolLookup = costPools.ToDictionary(
            cp => (cp.ProductId, cp.ProductVariantId),
            cp => cp.AverageUnitCost);

        var valuationLines = invRows.Select(x =>
        {
            var unitCost = poolLookup.TryGetValue((x.ProductId, x.ProductVariantId), out var pooledCost)
                ? pooledCost
                : x.CostPrice;
            var sellPrice = x.SellPriceOverride ?? x.ProductSellPrice;
            return new StockValuationLine(x.Category, x.StockQty, unitCost, sellPrice);
        });

        var valResult = ValuationCalculator.Calculate(valuationLines);

        decimal totalStockVolume = invRows.Sum(x => Math.Max(0m, x.StockQty));
        int lowStockCount = invRows.Count(x => x.StockQty > 0 && x.StockQty <= x.LowStockThreshold);
        int outOfStockCount = invRows.Count(x => x.StockQty <= 0);

        var invSummary = new InventorySummaryDto(
            TotalStockVolume: totalStockVolume,
            StockWorthAtCost: canViewCost ? valResult.CostValuation : 0m,
            RetailValuation: valResult.RetailValuation,
            LowStockCount: lowStockCount,
            OutOfStockCount: outOfStockCount);

        // 3. Payment Breakdown & Dual Interpretation of Collected vs Outstanding:
        // - Collected amount: broader same-day collected figure across ALL customer payments recorded on this Date,
        //   regardless of when the original sale occurred (e.g. including installments on older sales).
        // - Outstanding amount: narrower, same-day-sale-specific figure = (Today's Sale Revenue) - (Payments for Today's Sales).
        var paymentsQuery = from cp in _db.Set<CustomerPayment>().AsNoTracking()
                            join s in _db.Set<Sale>().AsNoTracking() on cp.SaleId equals s.Id
                            where cp.PaymentDate == request.Date
                               && s.Status != SaleStatus.Voided
                            select new
                            {
                                s.BranchId,
                                cp.Amount,
                                cp.PaymentMode,
                                cp.SaleId
                            };

        if (request.BranchIds != null && request.BranchIds.Length > 0)
        {
            paymentsQuery = paymentsQuery.Where(x => request.BranchIds.Contains(x.BranchId));
        }

        var paymentsToday = await paymentsQuery.ToListAsync(ct);

        // Account-level payments received on this Date count toward daily collections once
        // (subsequent allocations only create CustomerPaymentAllocation rows, never duplicate receipts).
        var accountPaymentsQuery = _db.Set<Muhaasib.Domain.Customers.CustomerAccountPayment>()
            .AsNoTracking()
            .Where(ap => ap.PaymentDate == request.Date);

        // CustomerAccountPayment has tenant-only RLS; enforce caller's branch access before caller filter.
        if (!_scope.AllBranches)
        {
            accountPaymentsQuery = accountPaymentsQuery.Where(ap => _scope.BranchIds.Contains(ap.BranchId));
        }

        if (request.BranchIds != null && request.BranchIds.Length > 0)
        {
            accountPaymentsQuery = accountPaymentsQuery.Where(ap => request.BranchIds.Contains(ap.BranchId));
        }

        var accountPaymentsToday = await accountPaymentsQuery
            .Select(ap => new { ap.BranchId, ap.Amount, ap.PaymentMode })
            .ToListAsync(ct);

        decimal cash = 0m, upi = 0m, debitCard = 0m, creditCard = 0m, other = 0m;
        void AccumulatePaymentMode(string paymentMode, decimal amount)
        {
            var mode = paymentMode.Trim();
            if (string.Equals(mode, PaymentMode.Cash, StringComparison.OrdinalIgnoreCase))
            {
                cash += amount;
            }
            else if (string.Equals(mode, PaymentMode.UPI, StringComparison.OrdinalIgnoreCase))
            {
                upi += amount;
            }
            else if (string.Equals(mode, PaymentMode.DebitCard, StringComparison.OrdinalIgnoreCase))
            {
                debitCard += amount;
            }
            else if (string.Equals(mode, PaymentMode.CreditCard, StringComparison.OrdinalIgnoreCase))
            {
                creditCard += amount;
            }
            else
            {
                // Legacy Card, Credit, etc. bucket into Other
                other += amount;
            }
        }

        foreach (var p in paymentsToday)
        {
            AccumulatePaymentMode(p.PaymentMode, p.Amount);
        }

        foreach (var ap in accountPaymentsToday)
        {
            AccumulatePaymentMode(ap.PaymentMode, ap.Amount);
        }

        decimal totalPayments = cash + upi + debitCard + creditCard + other;
        var paymentBreakdown = new PaymentBreakdownDto(cash, upi, other, totalPayments, debitCard, creditCard);

        decimal collectedAmount = totalPayments;

        var todaySaleIdsSet = saleIds.ToHashSet();
        decimal collectedForTodaySales = paymentsToday
            .Where(p => todaySaleIdsSet.Contains(p.SaleId))
            .Sum(p => p.Amount);

        // Account-payment allocations update Sale.AmountPaid without creating CustomerPayment rows.
        // Include unreversed allocations for today's invoices in outstanding calculation only
        // (never in Payments/CollectedAmount, so original account receipts are counted once).
        decimal allocatedForTodaySales = 0m;
        if (todaySaleIdsSet.Count > 0)
        {
            var allocsForToday = await _db.Set<Muhaasib.Domain.Customers.CustomerPaymentAllocation>()
                .AsNoTracking()
                .Where(a => a.SaleId != null && todaySaleIdsSet.Contains(a.SaleId.Value))
                .Select(a => new { a.Id, a.Amount })
                .ToListAsync(ct);

            if (allocsForToday.Count > 0)
            {
                var reversedAllocIds = await _db.Set<Muhaasib.Domain.Customers.CustomerPaymentAllocationReversal>()
                    .AsNoTracking()
                    .Where(r => r.SaleId != null && todaySaleIdsSet.Contains(r.SaleId.Value))
                    .Select(r => r.CustomerPaymentAllocationId)
                    .ToListAsync(ct);
                var reversedSet = reversedAllocIds.ToHashSet();
                allocatedForTodaySales = allocsForToday
                    .Where(a => !reversedSet.Contains(a.Id))
                    .Sum(a => a.Amount);
            }
        }

        decimal outstandingAmount = Math.Max(0m, revenue - collectedForTodaySales - allocatedForTodaySales);

        // 4. Sales by Category (all tenant catalog + sold categories, zero-filled if no sales)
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
                    Revenue = g.Sum(l => l.Taxable + l.Cgst + l.Sgst + l.Igst),
                    ItemsSold = g.Where(l => !l.IsGift).Sum(l => l.Qty)
                });

        var allCategoryNames = catalogCategories
            .Union(categoryGroups.Keys)
            .Distinct()
            .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var byCategory = allCategoryNames.Select(cat =>
        {
            if (categoryGroups.TryGetValue(cat, out var stats))
            {
                return new CategorySalesDto(cat, stats.Revenue, stats.ItemsSold);
            }
            return new CategorySalesDto(cat, 0m, 0);
        }).ToList();

        // 5. Itemized Sales Log (audit detail for every sold line)
        var salesDict = sales.ToDictionary(s => s.Id);
        var itemizedLog = lines
            .OrderBy(l => salesDict[l.SaleId].InvoiceNumber)
            .ThenBy(l => l.ItemName)
            .Select(l =>
            {
                var s = salesDict[l.SaleId];
                return new ItemizedSaleLineDto(
                    InvoiceNumber: s.InvoiceNumber,
                    Date: request.Date,
                    CustomerName: s.CustomerName ?? "",
                    ItemName: l.ItemName,
                    Qty: l.Qty,
                    SellingValue: l.Taxable + l.Cgst + l.Sgst + l.Igst,
                    CostValue: canViewCost ? l.Qty * (l.PurchasePriceSnapshot ?? 0m) : 0m,
                    Gst: l.Cgst + l.Sgst + l.Igst,
                    Imei: l.Imei,
                    PaymentMode: s.PaymentMode);
            })
            .ToList();

        var lowStockAlerts = invRows
            .Where(x => x.StockQty <= x.LowStockThreshold)
            .OrderBy(x => x.StockQty)
            .ThenBy(x => x.ProductName, StringComparer.OrdinalIgnoreCase)
            .Select(x => new LowStockAlertDto(
                x.BranchId,
                x.ProductId,
                x.ProductVariantId,
                x.ProductName,
                x.StockQty,
                x.LowStockThreshold,
                x.StockQty <= 0 ? "OutOfStock" : "LowStock"))
            .ToList();

        var discrepanciesQuery = from d in _db.Set<PendingStockDiscrepancy>().AsNoTracking()
                                 join p in _db.Set<Product>().AsNoTracking() on d.ProductId equals p.Id
                                 where d.Status == StockDiscrepancyStatus.Pending
                                 select new { Discrepancy = d, ProductName = p.Name };

        if (request.BranchIds != null && request.BranchIds.Length > 0)
        {
            discrepanciesQuery = discrepanciesQuery.Where(x => request.BranchIds.Contains(x.Discrepancy.BranchId));
        }

        var pendingDiscrepancies = await discrepanciesQuery
            .OrderByDescending(x => x.Discrepancy.CreatedAt)
            .ThenBy(x => x.Discrepancy.Id)
            .Select(x => new PendingStockDiscrepancySummaryDto(
                x.Discrepancy.Id,
                x.Discrepancy.BranchId,
                x.Discrepancy.SaleId,
                x.Discrepancy.InvoiceNumber,
                x.Discrepancy.ProductId,
                x.Discrepancy.ProductVariantId,
                x.ProductName,
                x.Discrepancy.RequestedQty,
                x.Discrepancy.AvailableQtyBeforeSale,
                x.Discrepancy.ShortageQty,
                x.Discrepancy.IsOfflineSync,
                x.Discrepancy.CreatedAt,
                x.Discrepancy.CreatedBy,
                x.Discrepancy.DeviceId))
            .ToListAsync(ct);

        // Savings deposits are customer liability receipts — tracked separately and NEVER added to revenue, profit, or sales payments (invariant 5).
        var savingsDepositQuery = _db.Set<Muhaasib.Domain.Savings.CustomerSavingsLedgerEntry>()
            .AsNoTracking()
            .Where(e => e.EntryType == Muhaasib.Domain.Savings.SavingsLedgerEntryType.Deposit
                && e.EntryDate == request.Date);
        if (!_scope.AllBranches)
        {
            savingsDepositQuery = savingsDepositQuery.Where(e => e.BranchId.HasValue && _scope.BranchIds.Contains(e.BranchId.Value));
        }
        if (request.BranchIds != null && request.BranchIds.Length > 0)
        {
            savingsDepositQuery = savingsDepositQuery.Where(e => e.BranchId.HasValue && request.BranchIds.Contains(e.BranchId.Value));
        }
        var savingsDepositsCollected = await savingsDepositQuery.SumAsync(e => (decimal?)e.Credit, ct) ?? 0m;

        return new DailySalesReportDto(
            Date: request.Date,
            Sales: salesSummary,
            Inventory: invSummary,
            Payments: paymentBreakdown,
            ByCategory: byCategory,
            ItemizedLog: itemizedLog,
            CollectedAmount: collectedAmount,
            OutstandingAmount: outstandingAmount,
            LowStockAlerts: lowStockAlerts,
            PendingStockDiscrepancyCount: pendingDiscrepancies.Count,
            PendingStockDiscrepancies: pendingDiscrepancies,
            SavingsDepositsCollected: savingsDepositsCollected);
    }

    private static TimeZoneInfo ResolveTimeZone(string timezoneId)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timezoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            if (string.Equals(timezoneId, "Asia/Kolkata", StringComparison.OrdinalIgnoreCase))
            {
                return TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
            }
            throw;
        }
    }
}
