using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.OpeningBalances;
using Muhaasib.Application.Reporting.DailySales;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Platform;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Reporting;

public record SalesMetrics(
    decimal Revenue,
    decimal BuyingCost,
    decimal Profit,
    decimal GstCollected,
    int InvoiceCount,
    decimal ItemsSold);

public record AuthorizedBranch(Guid Id, string Name);

public record AllocatedLineTotals(decimal Revenue, decimal Gst);

public record SalesReversalEntry(
    DateOnly Date,
    DateTimeOffset OccurredAt,
    Guid BranchId,
    string ReturnType,
    string ReferenceId,
    string? CustomerName,
    decimal Amount,
    string Description);

public sealed class PaymentModeAccumulator
{
    public decimal Cash { get; private set; }
    public decimal Upi { get; private set; }
    public decimal DebitCard { get; private set; }
    public decimal CreditCard { get; private set; }
    public decimal Other { get; private set; }

    public void Add(string? paymentMode, decimal amount)
    {
        var mode = (paymentMode ?? string.Empty).Trim();
        if (string.Equals(mode, PaymentMode.Cash, StringComparison.OrdinalIgnoreCase))
        {
            Cash += amount;
        }
        else if (string.Equals(mode, PaymentMode.UPI, StringComparison.OrdinalIgnoreCase))
        {
            Upi += amount;
        }
        else if (string.Equals(mode, PaymentMode.DebitCard, StringComparison.OrdinalIgnoreCase))
        {
            DebitCard += amount;
        }
        else if (string.Equals(mode, PaymentMode.CreditCard, StringComparison.OrdinalIgnoreCase))
        {
            CreditCard += amount;
        }
        else
        {
            Other += amount;
        }
    }

    public PaymentBreakdownDto ToDto()
    {
        var total = Cash + Upi + DebitCard + CreditCard + Other;
        return new PaymentBreakdownDto(Cash, Upi, Other, total, DebitCard, CreditCard);
    }
}

public static class ReportAggregationHelpers
{
    public const int MaxRangeDays = 366;

    public static async Task<bool> IsLiveOwnerAsync(
        IReportingDbContext db,
        Guid tenantId,
        Guid userId,
        CancellationToken ct)
    {
        var rows = await (
            from ura in db.Set<UserRoleAssignment>().IgnoreQueryFilters().AsNoTracking()
            join r in db.Set<Role>().IgnoreQueryFilters().AsNoTracking() on ura.RoleId equals r.Id
            join b in db.Set<Branch>().IgnoreQueryFilters().AsNoTracking() on ura.BranchId equals b.Id into branchGroup
            from b in branchGroup.DefaultIfEmpty()
            where r.TenantId == tenantId && ura.UserId == userId && r.IsOwner
            select new { BranchId = b == null ? (Guid?)null : b.Id })
            .ToListAsync(ct);

        return rows.Any(x => x.BranchId == null);
    }

    public static async Task<bool> HasLiveOwnerOrPermissionAsync(
        IReportingDbContext db,
        Guid tenantId,
        Guid userId,
        string permissionCode,
        CancellationToken ct)
    {
        if (await IsLiveOwnerAsync(db, tenantId, userId, ct))
        {
            return true;
        }

        return await db.Set<UserRoleAssignment>().IgnoreQueryFilters().AsNoTracking()
            .Join(db.Set<Role>().IgnoreQueryFilters().AsNoTracking(),
                ura => ura.RoleId,
                r => r.Id,
                (ura, r) => new { ura.UserId, ura.RoleId, r.TenantId })
            .Where(x => x.TenantId == tenantId && x.UserId == userId)
            .Join(db.Set<RolePermission>().IgnoreQueryFilters().AsNoTracking(),
                x => x.RoleId,
                rp => rp.RoleId,
                (_, rp) => rp.PermissionCode)
            .AnyAsync(code => code == permissionCode, ct);
    }

    public static SalesMetrics ComputeSalesMetrics(
        IEnumerable<Sale> sales,
        IEnumerable<SaleItem> lines)
    {
        var salesList = sales as IReadOnlyList<Sale> ?? sales.ToList();
        var linesList = lines as IReadOnlyList<SaleItem> ?? lines.ToList();

        decimal revenue = salesList.Sum(s => s.GrandTotal);
        decimal buyingCost = linesList.Where(li => !li.IsGift).Sum(li => li.Qty * (li.PurchasePriceSnapshot ?? 0m));
        decimal profit = revenue - buyingCost;
        decimal gstCollected = linesList.Sum(li => li.Cgst + li.Sgst + li.Igst);
        int invoiceCount = salesList.Count;
        decimal itemsSold = linesList.Where(li => !li.IsGift).Sum(li => li.Qty);

        return new SalesMetrics(
            Revenue: revenue,
            BuyingCost: buyingCost,
            Profit: profit,
            GstCollected: gstCollected,
            InvoiceCount: invoiceCount,
            ItemsSold: itemsSold);
    }

    public static SalesSummaryDto SumSalesSummaries(IEnumerable<SalesSummaryDto> rows)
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

    public static PaymentBreakdownDto SumPaymentBreakdowns(IEnumerable<PaymentBreakdownDto> rows)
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

    public static async Task<TimeZoneInfo> ResolveTenantTimeZoneAsync(
        IReportingDbContext db,
        Guid tenantId,
        CancellationToken ct)
    {
        var tenant = await db.Set<Tenant>()
            .Where(t => t.Id == tenantId)
            .Select(t => new { t.Timezone })
            .FirstOrDefaultAsync(ct);

        var timezoneId = tenant?.Timezone ?? "Asia/Kolkata";
        if (!string.Equals(timezoneId, "Asia/Kolkata", StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainValidationException(
                "unsupported_timezone",
                $"Tenant timezone '{timezoneId}' is not supported. Only 'Asia/Kolkata' is currently supported.");
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
        }
    }

    public static (DateTimeOffset StartUtc, DateTimeOffset EndUtc) GetUtcDateRange(
        DateOnly fromInclusive,
        DateOnly toInclusive,
        TimeZoneInfo tz)
    {
        var startLocal = fromInclusive.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var startUtc = new DateTimeOffset(startLocal, tz.GetUtcOffset(startLocal)).ToUniversalTime();

        var endLocal = toInclusive.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var endUtc = new DateTimeOffset(endLocal, tz.GetUtcOffset(endLocal)).ToUniversalTime();

        return (startUtc, endUtc);
    }

    public static async Task<List<AuthorizedBranch>> ResolveAuthorizedBranchesAsync(
        IReportingDbContext db,
        IAccessScope scope,
        Guid[]? requestedBranchIds,
        CancellationToken ct)
    {
        var branchesQuery = db.Set<Branch>().AsNoTracking()
            .Where(b => b.TenantId == scope.TenantId);

        if (!scope.AllBranches)
        {
            branchesQuery = branchesQuery.Where(b => scope.BranchIds.Contains(b.Id));
        }

        if (requestedBranchIds is { Length: > 0 })
        {
            var requestedSet = requestedBranchIds.ToHashSet();
            branchesQuery = branchesQuery.Where(b => requestedSet.Contains(b.Id));
        }

        return await branchesQuery
            .OrderBy(b => b.Name)
            .ThenBy(b => b.Id)
            .Select(b => new AuthorizedBranch(b.Id, b.Name))
            .ToListAsync(ct);
    }

    /// <summary>
    /// Allocates invoice-level discounted revenue and GST proportionally across positive line items
    /// using floor-to-cents plus largest-remainder distribution so shares are never negative and
    /// reconcile exactly to <c>Sale.GrandTotal</c> and <c>Sale.TotalCgst + Sale.TotalSgst + Sale.TotalIgst</c>.
    /// </summary>
    public static Dictionary<Guid, AllocatedLineTotals> AllocateInvoiceTotalsAcrossLines(
        IEnumerable<Sale> sales,
        IReadOnlyDictionary<Guid, List<SaleItem>> linesBySaleId)
    {
        var result = new Dictionary<Guid, AllocatedLineTotals>();
        foreach (var sale in sales)
        {
            if (!linesBySaleId.TryGetValue(sale.Id, out var saleLines) || saleLines.Count == 0)
                continue;

            var lineGrossWeights = saleLines.Select(l => Math.Max(0m, l.Taxable + l.Cgst + l.Sgst + l.Igst)).ToArray();
            var lineGstWeights = saleLines.Select(l => Math.Max(0m, l.Cgst + l.Sgst + l.Igst)).ToArray();
            var headerGst = Math.Max(0m, sale.TotalCgst + sale.TotalSgst + sale.TotalIgst);

            var revShares = AllocateNonNegativeShares(Math.Max(0m, sale.GrandTotal), lineGrossWeights);
            var gstShares = AllocateNonNegativeShares(headerGst, lineGstWeights);

            for (var i = 0; i < saleLines.Count; i++)
            {
                result[saleLines[i].Id] = new AllocatedLineTotals(revShares[i], gstShares[i]);
            }
        }

        return result;
    }

    public static decimal[] AllocateNonNegativeShares(decimal targetTotal, IReadOnlyList<decimal> weights)
    {
        var count = weights.Count;
        var shares = new decimal[count];
        if (count == 0 || targetTotal <= 0m)
            return shares;

        var totalWeight = 0m;
        for (var i = 0; i < count; i++)
        {
            if (weights[i] > 0m)
                totalWeight += weights[i];
        }

        if (totalWeight <= 0m)
            return shares;

        // If weights already sum exactly to targetTotal, preserve exact per-line figures.
        if (totalWeight == targetTotal)
        {
            for (var i = 0; i < count; i++)
                shares[i] = weights[i] > 0m ? weights[i] : 0m;
            return shares;
        }

        var targetPaise = (long)Math.Round(targetTotal * 100m, MidpointRounding.AwayFromZero);
        var basePaise = new long[count];
        var remainders = new (int Index, decimal Fraction)[count];
        long assignedPaise = 0;

        for (var i = 0; i < count; i++)
        {
            if (weights[i] <= 0m)
            {
                remainders[i] = (i, -1m);
                continue;
            }

            var exactPaise = targetPaise * weights[i] / totalWeight;
            var floored = (long)Math.Floor(exactPaise);
            basePaise[i] = floored;
            assignedPaise += floored;
            remainders[i] = (i, exactPaise - floored);
        }

        var leftover = targetPaise - assignedPaise;
        if (leftover > 0)
        {
            var ordered = remainders
                .Where(r => r.Fraction >= 0m)
                .OrderByDescending(r => r.Fraction)
                .ThenBy(r => r.Index)
                .ToList();

            var idx = 0;
            while (leftover > 0 && ordered.Count > 0)
            {
                basePaise[ordered[idx].Index]++;
                leftover--;
                idx = (idx + 1) % ordered.Count;
            }
        }

        for (var i = 0; i < count; i++)
            shares[i] = basePaise[i] / 100m;

        return shares;
    }

    /// <summary>
    /// Resolves dated unit costs for non-gift sale lines whose <c>PurchasePriceSnapshot</c> is null,
    /// strictly as of <c>Sale.SaleDate</c> (never using current live <c>InventoryCostPool</c>, which
    /// can drift after later purchases). Prefers the posted <c>Sale</c> inventory movement's unit cost,
    /// then the latest <c>InventoryCostHistory</c> entry with <c>CreatedAt &lt;= SaleDate</c>, and
    /// finally <c>0m</c> when no historical cost existed at sale time.
    /// </summary>
    public static async Task<Dictionary<Guid, decimal>> ResolveDatedFallbackUnitCostsAsync(
        IReportingDbContext db,
        IEnumerable<(Guid LineId, Guid SaleId, DateTimeOffset SaleDate, Guid? ProductId, Guid? ProductVariantId, bool IsGift, decimal? PurchasePriceSnapshot)> lines,
        CancellationToken ct)
    {
        var missing = lines
            .Where(l => !l.IsGift && !l.PurchasePriceSnapshot.HasValue && l.ProductId.HasValue)
            .ToList();

        var result = new Dictionary<Guid, decimal>(missing.Count);
        if (missing.Count == 0)
            return result;

        var saleRefIds = missing.Select(l => l.SaleId.ToString()).Distinct().ToList();
        var productIds = missing.Select(l => l.ProductId!.Value).Distinct().ToList();
        var maxSaleDate = missing.Max(l => l.SaleDate);

        var saleMovements = await db.Set<InventoryMovement>().AsNoTracking()
            .Where(m => m.MovementType == MovementType.Sale
                     && saleRefIds.Contains(m.RefId)
                     && productIds.Contains(m.ProductId))
            .Select(m => new { m.RefId, m.ProductId, m.ProductVariantId, m.QtyDelta, m.UnitCost })
            .ToListAsync(ct);

        var movementCostByKey = saleMovements
            .GroupBy(m => (m.RefId, m.ProductId, m.ProductVariantId))
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var totalQty = g.Sum(x => Math.Abs(x.QtyDelta));
                    return totalQty > 0
                        ? Money.Round2(g.Sum(x => Math.Abs(x.QtyDelta) * x.UnitCost) / totalQty)
                        : g.First().UnitCost;
                });

        var costHistory = await db.Set<InventoryCostHistory>().AsNoTracking()
            .Where(h => productIds.Contains(h.ProductId) && h.CreatedAt <= maxSaleDate)
            .OrderByDescending(h => h.CreatedAt)
            .Select(h => new { h.ProductId, h.ProductVariantId, h.NewAvgCost, h.CreatedAt })
            .ToListAsync(ct);

        var historyByKey = costHistory
            .GroupBy(h => (h.ProductId, h.ProductVariantId))
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var line in missing)
        {
            var prodId = line.ProductId!.Value;
            var mvKey = (line.SaleId.ToString(), prodId, line.ProductVariantId);
            if (movementCostByKey.TryGetValue(mvKey, out var mvCost))
            {
                result[line.LineId] = mvCost;
                continue;
            }

            if (historyByKey.TryGetValue((prodId, line.ProductVariantId), out var exactHist))
            {
                var asOf = exactHist.FirstOrDefault(h => h.CreatedAt <= line.SaleDate);
                if (asOf is not null)
                {
                    result[line.LineId] = asOf.NewAvgCost;
                    continue;
                }
            }

            if (line.ProductVariantId.HasValue
                && historyByKey.TryGetValue((prodId, null), out var prodHist))
            {
                var asOf = prodHist.FirstOrDefault(h => h.CreatedAt <= line.SaleDate);
                if (asOf is not null)
                {
                    result[line.LineId] = asOf.NewAvgCost;
                    continue;
                }
            }

            result[line.LineId] = 0m;
        }

        return result;
    }

    /// <summary>
    /// Loads sales void, refund, and exchange reversals in the requested IST date range.
    /// Named-customer exchanges written by <c>ExchangeSaleHandler</c> through <c>RecordRefundCreditAsync</c>
    /// are reclassified from <c>Refund</c> to <c>ExchangeReturn</c> (1:1 consumption, zero double-counting).
    /// </summary>
    public static async Task<List<SalesReversalEntry>> LoadSalesReversalsAsync(
        IReportingDbContext db,
        DateOnly from,
        DateOnly to,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        TimeZoneInfo tz,
        IReadOnlySet<Guid> allowedBranches,
        CancellationToken ct)
    {
        var entries = new List<SalesReversalEntry>();
        if (allowedBranches.Count == 0)
            return entries;

        var endExclusiveDate = to.AddDays(1);

        var reversals = await db.Set<CustomerLedgerEntry>().AsNoTracking()
            .Where(e => (e.EntryType == CustomerLedgerEntryType.InvoiceVoid
                      || e.EntryType == CustomerLedgerEntryType.Refund)
                     && e.Credit > 0m
                     && e.EntryDate >= from
                     && e.EntryDate < endExclusiveDate
                     && e.BranchId.HasValue
                     && allowedBranches.Contains(e.BranchId.Value))
            .Select(e => new { e.Id, e.CustomerId, e.SaleId, e.BranchId, e.EntryType, e.Credit, e.EntryDate, e.RefId, e.CreatedAt })
            .ToListAsync(ct);

        var customerIds = reversals.Select(r => r.CustomerId).Distinct().ToList();
        var customerNames = customerIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Set<Customer>().AsNoTracking()
                .Where(c => customerIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        var exchanges = await db.Set<SaleExchange>().AsNoTracking()
            .Where(ex => ex.CreatedAt >= startUtc
                      && ex.CreatedAt < endUtc
                      && allowedBranches.Contains(ex.BranchId))
            .Select(ex => new { ex.Id, ex.OriginalSaleId, ex.BranchId, ex.ReturnAmount, ex.Reason, ex.CreatedAt })
            .ToListAsync(ct);

        // Index exchanges by (OriginalSaleId, localDate, ReturnAmount) for 1:1 matching with named-customer Refund ledger entries.
        var unmatchedExchanges = exchanges
            .Select(ex => new
            {
                Exchange = ex,
                Date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ex.CreatedAt, tz).DateTime)
            })
            .ToList();
        var matchedExchangeIds = new HashSet<Guid>();

        foreach (var r in reversals)
        {
            var returnType = r.EntryType;
            var description = r.EntryType == CustomerLedgerEntryType.InvoiceVoid
                ? "Invoice void reversal"
                : "Sales refund reversal";

            if (r.EntryType == CustomerLedgerEntryType.Refund && r.SaleId.HasValue)
            {
                var matched = unmatchedExchanges.FirstOrDefault(x =>
                    !matchedExchangeIds.Contains(x.Exchange.Id)
                    && x.Exchange.OriginalSaleId == r.SaleId.Value
                    && x.Date == r.EntryDate
                    && x.Exchange.ReturnAmount == r.Credit);

                if (matched is not null)
                {
                    matchedExchangeIds.Add(matched.Exchange.Id);
                    returnType = "ExchangeReturn";
                    description = $"Customer exchange return - {matched.Exchange.Reason}";
                }
            }

            entries.Add(new SalesReversalEntry(
                Date: r.EntryDate,
                OccurredAt: r.CreatedAt,
                BranchId: r.BranchId!.Value,
                ReturnType: returnType,
                ReferenceId: r.RefId ?? r.Id.ToString(),
                CustomerName: customerNames.GetValueOrDefault(r.CustomerId),
                Amount: r.Credit,
                Description: description));
        }

        var walkInAuditEvents = await db.Set<AuditLogEntry>().AsNoTracking()
            .Where(a => a.EntityType == "Sale"
                     && (a.Action == "sale.voided" || a.Action == "sale.refunded")
                     && a.OccurredAt >= startUtc
                     && a.OccurredAt < endUtc)
            .Select(a => new { a.Id, a.Action, a.EntityId, a.ChangesJson, a.OccurredAt })
            .ToListAsync(ct);

        var auditSaleIds = new List<Guid>();
        foreach (var ev in walkInAuditEvents)
        {
            if (Guid.TryParse(ev.EntityId, out var sid))
                auditSaleIds.Add(sid);
        }

        var remainingExchanges = unmatchedExchanges
            .Where(x => !matchedExchangeIds.Contains(x.Exchange.Id))
            .ToList();

        var candidateWalkInIds = auditSaleIds
            .Concat(remainingExchanges.Select(x => x.Exchange.OriginalSaleId))
            .Distinct()
            .ToList();

        var walkInSales = candidateWalkInIds.Count == 0
            ? new Dictionary<Guid, WalkInSaleInfo>()
            : await db.Set<Sale>().AsNoTracking()
                .Where(s => candidateWalkInIds.Contains(s.Id)
                         && s.CustomerId == null
                         && InvoiceType.CompletedSaleTypes.Contains(s.InvoiceType)
                         && allowedBranches.Contains(s.BranchId))
                .ToDictionaryAsync(
                    s => s.Id,
                    s => new WalkInSaleInfo(s.BranchId, s.InvoiceNumber, s.CustomerName, s.GrandTotal),
                    ct);

        foreach (var ev in walkInAuditEvents)
        {
            if (!Guid.TryParse(ev.EntityId, out var saleId)) continue;
            if (!walkInSales.TryGetValue(saleId, out var ws)) continue;

            var eventDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ev.OccurredAt, tz).DateTime);
            if (ev.Action == "sale.voided")
            {
                var amount = TryReadDecimalProperty(ev.ChangesJson, "GrandTotal") ?? ws.GrandTotal;
                if (amount > 0m)
                {
                    entries.Add(new SalesReversalEntry(
                        Date: eventDate,
                        OccurredAt: ev.OccurredAt,
                        BranchId: ws.BranchId,
                        ReturnType: CustomerLedgerEntryType.InvoiceVoid,
                        ReferenceId: ws.InvoiceNumber,
                        CustomerName: ws.CustomerName ?? "Walk-in",
                        Amount: amount,
                        Description: $"Walk-in invoice void reversal {ws.InvoiceNumber}"));
                }
            }
            else if (ev.Action == "sale.refunded")
            {
                var refundAmount = TryReadDecimalProperty(ev.ChangesJson, "RefundAmount");
                if (refundAmount is > 0m)
                {
                    entries.Add(new SalesReversalEntry(
                        Date: eventDate,
                        OccurredAt: ev.OccurredAt,
                        BranchId: ws.BranchId,
                        ReturnType: CustomerLedgerEntryType.Refund,
                        ReferenceId: ws.InvoiceNumber,
                        CustomerName: ws.CustomerName ?? "Walk-in",
                        Amount: refundAmount.Value,
                        Description: $"Walk-in sales refund {ws.InvoiceNumber}"));
                }
            }
        }

        foreach (var x in remainingExchanges)
        {
            if (!walkInSales.TryGetValue(x.Exchange.OriginalSaleId, out var ws)) continue;
            entries.Add(new SalesReversalEntry(
                Date: x.Date,
                OccurredAt: x.Exchange.CreatedAt,
                BranchId: ws.BranchId,
                ReturnType: "ExchangeReturn",
                ReferenceId: ws.InvoiceNumber,
                CustomerName: ws.CustomerName ?? "Walk-in",
                Amount: x.Exchange.ReturnAmount,
                Description: $"Walk-in exchange return {ws.InvoiceNumber} - {x.Exchange.Reason}"));
        }

        // Standalone walk-in no-bill return credit notes have no customer ledger entry or sale.refunded audit event.
        var noBillWalkInCreditNotes = await db.Set<CreditNote>().AsNoTracking()
            .Where(cn => cn.IsNoBillReturn
                      && cn.CustomerId == null
                      && cn.CreditNoteDate >= from
                      && cn.CreditNoteDate < endExclusiveDate
                      && allowedBranches.Contains(cn.BranchId))
            .Select(cn => new { cn.BranchId, cn.CreditNoteDate, cn.CreatedAt, cn.CreditNoteNumber, cn.CustomerName, cn.GrandTotal, cn.Reason })
            .ToListAsync(ct);

        foreach (var cn in noBillWalkInCreditNotes)
        {
            entries.Add(new SalesReversalEntry(
                Date: cn.CreditNoteDate,
                OccurredAt: cn.CreatedAt,
                BranchId: cn.BranchId,
                ReturnType: CustomerLedgerEntryType.Refund,
                ReferenceId: cn.CreditNoteNumber,
                CustomerName: cn.CustomerName,
                Amount: cn.GrandTotal,
                Description: $"No-bill credit note {cn.CreditNoteNumber} - {cn.Reason}"));
        }

        return entries;
    }

    public static decimal? TryReadDecimalProperty(string? json, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase)) continue;
                if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetDecimal(out var dec))
                    return dec;
                if (prop.Value.ValueKind == JsonValueKind.String
                    && decimal.TryParse(prop.Value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
                    return parsed;
            }
        }
        catch (JsonException)
        {
            return null;
        }
        return null;
    }

    public static string? TryReadStringProperty(string? json, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase)) continue;
                if (prop.Value.ValueKind == JsonValueKind.String)
                    return prop.Value.GetString();
            }
        }
        catch (JsonException)
        {
            return null;
        }
        return null;
    }

    public static (bool Present, Guid? Value) TryReadGuidProperty(string? json, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(json)) return (false, null);
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return (false, null);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase)) continue;
                if (prop.Value.ValueKind == JsonValueKind.Null) return (true, null);
                if (prop.Value.ValueKind == JsonValueKind.String && Guid.TryParse(prop.Value.GetString(), out var g))
                    return (true, g);
                return (true, null);
            }
        }
        catch (JsonException)
        {
            return (false, null);
        }
        return (false, null);
    }

    public static string EscapeCsvText(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var safe = OpeningBalanceCsvCodec.NeutralizeFormulaInjection(value);
        bool mustQuote = safe.Contains(',') || safe.Contains('"') || safe.Contains('\r') || safe.Contains('\n');
        return mustQuote ? $"\"{safe.Replace("\"", "\"\"")}\"" : safe;
    }

    public static string FormatCsvDecimal(decimal value)
        => value.ToString("0.00", CultureInfo.InvariantCulture);

    public static byte[] ToUtf8CsvBytes(string csv)
    {
        var encoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        var preamble = encoding.GetPreamble();
        var data = encoding.GetBytes(csv);
        var bytes = new byte[preamble.Length + data.Length];
        Buffer.BlockCopy(preamble, 0, bytes, 0, preamble.Length);
        Buffer.BlockCopy(data, 0, bytes, preamble.Length, data.Length);
        return bytes;
    }

    private sealed record WalkInSaleInfo(Guid BranchId, string InvoiceNumber, string? CustomerName, decimal GrandTotal);
}
