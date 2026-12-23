using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.OpeningBalances;
using Muhaasib.Application.Reporting.DailySales;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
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
    int ItemsSold);

public record AuthorizedBranch(Guid Id, string Name);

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

    public static SalesMetrics ComputeSalesMetrics(
        IEnumerable<Sale> sales,
        IEnumerable<SaleItem> lines)
    {
        var salesList = sales as IReadOnlyList<Sale> ?? sales.ToList();
        var linesList = lines as IReadOnlyList<SaleItem> ?? lines.ToList();

        decimal revenue = salesList.Sum(s => s.GrandTotal);
        decimal buyingCost = linesList.Where(li => !li.IsGift).Sum(li => li.Qty * (li.PurchasePriceSnapshot ?? 0m));
        decimal profit = revenue - buyingCost;
        decimal gstCollected = linesList.Sum(li => li.Cgst + li.Sgst);
        int invoiceCount = salesList.Count;
        int itemsSold = linesList.Where(li => !li.IsGift).Sum(li => li.Qty);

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
        int invoices = 0, items = 0;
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
    /// Allocates invoice-level discounts proportionally across positive line items so line revenues
    /// reconcile exactly to <c>Sale.GrandTotal</c>.
    /// </summary>
    public static Dictionary<Guid, decimal> AllocateInvoiceDiscountAcrossLines(
        IEnumerable<Sale> sales,
        IReadOnlyDictionary<Guid, List<SaleItem>> linesBySaleId)
    {
        var result = new Dictionary<Guid, decimal>();
        foreach (var sale in sales)
        {
            if (!linesBySaleId.TryGetValue(sale.Id, out var saleLines) || saleLines.Count == 0)
                continue;

            var lineGrossTotal = saleLines.Sum(l => l.Taxable + l.Cgst + l.Sgst);
            if (lineGrossTotal == sale.GrandTotal || lineGrossTotal <= 0m)
            {
                foreach (var l in saleLines)
                {
                    result[l.Id] = l.Taxable + l.Cgst + l.Sgst;
                }
                continue;
            }

            var lastPositiveIndex = -1;
            for (var i = saleLines.Count - 1; i >= 0; i--)
            {
                if (saleLines[i].Taxable + saleLines[i].Cgst + saleLines[i].Sgst > 0m)
                {
                    lastPositiveIndex = i;
                    break;
                }
            }

            var remaining = sale.GrandTotal;
            for (var i = 0; i < saleLines.Count; i++)
            {
                var line = saleLines[i];
                var gross = line.Taxable + line.Cgst + line.Sgst;
                if (gross <= 0m)
                {
                    result[line.Id] = 0m;
                    continue;
                }

                var share = i == lastPositiveIndex
                    ? remaining
                    : decimal.Round(sale.GrandTotal * gross / lineGrossTotal, 2, MidpointRounding.AwayFromZero);
                result[line.Id] = share;
                remaining -= share;
            }
        }

        return result;
    }

    /// <summary>
    /// Loads sales void, refund, and exchange reversals in the requested IST date range using the exact
    /// same authoritative sources as <c>GetCompleteBusinessLedgerHandler</c>:
    /// named-customer reversals from <c>CustomerLedgerEntry</c>, walk-in voids/refunds from
    /// <c>AuditLogEntry</c>, and walk-in exchanges from <c>SaleExchange</c>.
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
            .Select(e => new { e.Id, e.CustomerId, e.BranchId, e.EntryType, e.Credit, e.EntryDate, e.RefId, e.CreatedAt })
            .ToListAsync(ct);

        var customerIds = reversals.Select(r => r.CustomerId).Distinct().ToList();
        var customerNames = customerIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Set<Customer>().AsNoTracking()
                .Where(c => customerIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        foreach (var r in reversals)
        {
            entries.Add(new SalesReversalEntry(
                Date: r.EntryDate,
                OccurredAt: r.CreatedAt,
                BranchId: r.BranchId!.Value,
                ReturnType: r.EntryType,
                ReferenceId: r.RefId ?? r.Id.ToString(),
                CustomerName: customerNames.GetValueOrDefault(r.CustomerId),
                Amount: r.Credit,
                Description: r.EntryType == CustomerLedgerEntryType.InvoiceVoid
                    ? "Invoice void reversal"
                    : "Sales refund reversal"));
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

        var walkInExchanges = await db.Set<SaleExchange>().AsNoTracking()
            .Where(ex => ex.CreatedAt >= startUtc
                      && ex.CreatedAt < endUtc
                      && allowedBranches.Contains(ex.BranchId))
            .Select(ex => new { ex.Id, ex.OriginalSaleId, ex.BranchId, ex.ReturnAmount, ex.Reason, ex.CreatedAt })
            .ToListAsync(ct);

        var candidateWalkInIds = auditSaleIds
            .Concat(walkInExchanges.Select(ex => ex.OriginalSaleId))
            .Distinct()
            .ToList();

        var walkInSales = candidateWalkInIds.Count == 0
            ? new Dictionary<Guid, WalkInSaleInfo>()
            : await db.Set<Sale>().AsNoTracking()
                .Where(s => candidateWalkInIds.Contains(s.Id)
                         && s.CustomerId == null
                         && s.InvoiceType == InvoiceType.TaxInvoice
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

        foreach (var ex in walkInExchanges)
        {
            if (!walkInSales.TryGetValue(ex.OriginalSaleId, out var ws)) continue;
            var eventDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(ex.CreatedAt, tz).DateTime);
            entries.Add(new SalesReversalEntry(
                Date: eventDate,
                OccurredAt: ex.CreatedAt,
                BranchId: ws.BranchId,
                ReturnType: "ExchangeReturn",
                ReferenceId: ws.InvoiceNumber,
                CustomerName: ws.CustomerName ?? "Walk-in",
                Amount: ex.ReturnAmount,
                Description: $"Walk-in exchange return {ws.InvoiceNumber} - {ex.Reason}"));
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
