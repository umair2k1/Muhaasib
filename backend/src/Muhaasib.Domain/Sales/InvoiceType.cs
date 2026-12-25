namespace Muhaasib.Domain.Sales;

public static class InvoiceType
{
    public const string TaxInvoice = "TaxInvoice";
    public const string BillOfSupply = "BillOfSupply";
    public const string CashMemo = "CashMemo";
    public const string Estimate = "Estimate";
    public const string Quotation = "Quotation";

    public static readonly IReadOnlyList<string> CompletedSaleTypes = new[]
    {
        TaxInvoice,
        BillOfSupply,
        CashMemo
    };

    public static readonly IReadOnlyList<string> QuoteTypes = new[]
    {
        Estimate,
        Quotation
    };

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        TaxInvoice,
        BillOfSupply,
        CashMemo,
        Estimate,
        Quotation
    };

    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return TaxInvoice;
        }

        var trimmed = value.Trim();
        foreach (var candidate in All)
        {
            if (string.Equals(candidate, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }

        return trimmed;
    }

    public static bool IsCompletedSale(string invoiceType)
        => string.Equals(invoiceType, TaxInvoice, StringComparison.Ordinal)
           || string.Equals(invoiceType, BillOfSupply, StringComparison.Ordinal)
           || string.Equals(invoiceType, CashMemo, StringComparison.Ordinal);

    public static bool IsQuote(string invoiceType)
        => string.Equals(invoiceType, Estimate, StringComparison.Ordinal)
           || string.Equals(invoiceType, Quotation, StringComparison.Ordinal);
}
