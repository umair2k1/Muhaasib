namespace Muhaasib.Domain.Documents;

public static class DocumentOwnerType
{
    public const string Purchase = "PURCHASE";
    public const string Expense = "EXPENSE";
    public const string SaleInvoice = "SALE_INVOICE";
    public const string SupplierReturn = "SUPPLIER_RETURN";
    public const string CreditNote = "CREDIT_NOTE";
    public const string DebitNote = "DEBIT_NOTE";
    public const string DeliveryChallan = "DELIVERY_CHALLAN";
    public const string PaymentReceipt = "PAYMENT_RECEIPT";
    public const string Report = "REPORT";
    public const string PurchaseExtractionDraft = "PURCHASE_EXTRACTION_DRAFT";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Purchase,
        Expense,
        SaleInvoice,
        SupplierReturn,
        CreditNote,
        DebitNote,
        DeliveryChallan,
        PaymentReceipt,
        Report,
        PurchaseExtractionDraft
    };

    public static bool TryNormalize(string? value, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var normalized = value.Trim().ToUpperInvariant();
        if (!All.Contains(normalized))
            return false;

        canonical = normalized;
        return true;
    }
}
