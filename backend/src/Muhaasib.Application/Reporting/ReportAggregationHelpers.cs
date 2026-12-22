using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.OpeningBalances;
using Muhaasib.Application.Reporting.DailySales;
using Muhaasib.Domain.Exceptions;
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
}
