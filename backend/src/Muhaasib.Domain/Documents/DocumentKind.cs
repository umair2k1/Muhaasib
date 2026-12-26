namespace Muhaasib.Domain.Documents;

public static class DocumentKind
{
    public const string PurchaseInvoice = "PURCHASE_INVOICE";
    public const string ExpenseReceipt = "EXPENSE_RECEIPT";
    public const string GeneratedInvoicePdf = "GENERATED_INVOICE_PDF";
    public const string GeneratedSupplierReturnPdf = "GENERATED_SUPPLIER_RETURN_PDF";
    public const string GeneratedCreditNotePdf = "GENERATED_CREDIT_NOTE_PDF";
    public const string GeneratedDebitNotePdf = "GENERATED_DEBIT_NOTE_PDF";
    public const string GeneratedDeliveryChallanPdf = "GENERATED_DELIVERY_CHALLAN_PDF";
    public const string GeneratedPaymentReceiptPdf = "GENERATED_PAYMENT_RECEIPT_PDF";
    public const string ReportArchive = "REPORT_ARCHIVE";
    public const string PurchaseExtractionSource = "PURCHASE_EXTRACTION_SOURCE";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        PurchaseInvoice,
        ExpenseReceipt,
        GeneratedInvoicePdf,
        GeneratedSupplierReturnPdf,
        GeneratedCreditNotePdf,
        GeneratedDebitNotePdf,
        GeneratedDeliveryChallanPdf,
        GeneratedPaymentReceiptPdf,
        ReportArchive,
        PurchaseExtractionSource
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

    public static bool IsValidForOwner(string ownerType, string documentKind) => ownerType switch
    {
        DocumentOwnerType.Purchase => documentKind == PurchaseInvoice,
        DocumentOwnerType.Expense => documentKind == ExpenseReceipt,
        DocumentOwnerType.SaleInvoice => documentKind == GeneratedInvoicePdf,
        DocumentOwnerType.SupplierReturn => documentKind == GeneratedSupplierReturnPdf,
        DocumentOwnerType.CreditNote => documentKind == GeneratedCreditNotePdf,
        DocumentOwnerType.DebitNote => documentKind == GeneratedDebitNotePdf,
        DocumentOwnerType.DeliveryChallan => documentKind == GeneratedDeliveryChallanPdf,
        DocumentOwnerType.PaymentReceipt => documentKind == GeneratedPaymentReceiptPdf,
        DocumentOwnerType.Report => documentKind == ReportArchive,
        DocumentOwnerType.PurchaseExtractionDraft => documentKind == PurchaseExtractionSource,
        _ => false
    };

    public static string DefaultForOwner(string ownerType) => ownerType switch
    {
        DocumentOwnerType.Purchase => PurchaseInvoice,
        DocumentOwnerType.Expense => ExpenseReceipt,
        DocumentOwnerType.SaleInvoice => GeneratedInvoicePdf,
        DocumentOwnerType.SupplierReturn => GeneratedSupplierReturnPdf,
        DocumentOwnerType.CreditNote => GeneratedCreditNotePdf,
        DocumentOwnerType.DebitNote => GeneratedDebitNotePdf,
        DocumentOwnerType.DeliveryChallan => GeneratedDeliveryChallanPdf,
        DocumentOwnerType.PaymentReceipt => GeneratedPaymentReceiptPdf,
        DocumentOwnerType.Report => ReportArchive,
        DocumentOwnerType.PurchaseExtractionDraft => PurchaseExtractionSource,
        _ => throw new ArgumentOutOfRangeException(nameof(ownerType), ownerType, "Unsupported document owner type.")
    };
}
