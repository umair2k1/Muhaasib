using Muhaasib.Application.Documents;

namespace Muhaasib.Application.Purchasing.Extraction;

public static class ExtractionMatchStatus
{
    public const string ExactBarcode = "EXACT_BARCODE";
    public const string ExactSku = "EXACT_SKU";
    public const string ExactName = "EXACT_NAME";
    public const string FuzzyMatch = "FUZZY_MATCH";
    public const string Unmatched = "UNMATCHED";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        ExactBarcode,
        ExactSku,
        ExactName,
        FuzzyMatch,
        Unmatched
    };

    public static bool TryNormalize(string? value, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var upper = value.Trim().ToUpperInvariant();
        if (!All.Contains(upper))
            return false;

        canonical = upper;
        return true;
    }
}

public sealed record InvoiceOcrStatusDto(
    bool Enabled,
    bool OnDeviceOnly,
    string Mode);

public sealed record ExtractedInvoiceLinePayload(
    int LineNumber,
    string? RawDescription = null,
    Guid? MatchedProductId = null,
    Guid? MatchedProductVariantId = null,
    string? MatchedProductName = null,
    string? MatchedVariantName = null,
    string MatchStatus = ExtractionMatchStatus.Unmatched,
    int MatchConfidencePercent = 0,
    bool IsUncertain = true,
    decimal? Qty = null,
    decimal? PurchaseRate = null,
    decimal? LineDiscount = null,
    string? HsnCode = null,
    decimal? GstRate = null,
    string? Unit = null,
    decimal? Mrp = null,
    bool? IsTaxCreditable = null);

public sealed record ExtractedInvoicePayload(
    string? SupplierName = null,
    string? SupplierGstin = null,
    string? SupplierPhone = null,
    string? SupplierInvoiceNo = null,
    DateOnly? PurchaseDate = null,
    string? DocumentClassification = null,
    decimal? Freight = null,
    decimal? PurchaseDiscount = null,
    decimal? NonCreditableTax = null,
    decimal? OtherAdjustments = null,
    decimal? PrintedBillTotal = null,
    IReadOnlyList<ExtractedInvoiceLinePayload>? Lines = null,
    string? TemplateId = null,
    bool MathVerified = false,
    decimal? MathDiscrepancy = null,
    bool UsedAiFallback = false,
    string? AiFallbackNote = null);

public sealed record CreatePurchaseExtractionDraftPayload(
    string ExtractionSource,
    string ExtractionEngine,
    bool OnDeviceProcessed,
    ExtractedInvoicePayload Extracted,
    string? ExtractionEngineVersion = null,
    string? RawOcrText = null);

public sealed record ReviewedInvoiceLineInput(
    Guid? ProductId,
    decimal Qty,
    decimal PurchaseRate,
    Guid? ProductVariantId = null,
    decimal LineDiscount = 0m,
    string? HsnCode = null,
    decimal? GstRate = null,
    bool IsTaxCreditable = true,
    IReadOnlyList<string>? Imeis = null,
    string? Unit = null,
    int? SourceLineNumber = null,
    bool UncertainMatchAcknowledged = false,
    InlineNewProductInput? NewProduct = null);

public sealed record ReviewedInvoicePayload(
    DateOnly PurchaseDate,
    IReadOnlyList<ReviewedInvoiceLineInput> Lines,
    Guid? SupplierId = null,
    string? SupplierName = null,
    string? SupplierPhone = null,
    string? SupplierAddress = null,
    string? SupplierGstin = null,
    string? SellerName = null,
    string? SellerPhone = null,
    string? SellerAddress = null,
    string? SupplierInvoiceNo = null,
    string? DocumentClassification = null,
    string? PlaceOfSupplyStateCode = null,
    decimal Freight = 0m,
    decimal PurchaseDiscount = 0m,
    decimal NonCreditableTax = 0m,
    decimal OtherAdjustments = 0m,
    decimal? PrintedBillTotal = null,
    decimal AmountPaid = 0m,
    string? PaymentMode = null,
    Guid? PaymentAccountId = null,
    Guid? SupplierPaymentApprovalRequestId = null,
    string? DuplicateOverrideReason = null);

public sealed record PurchaseExtractionDraftSummaryDto(
    Guid Id,
    Guid BranchId,
    Guid SourceAttachmentId,
    string ExtractionSource,
    string ExtractionEngine,
    bool OnDeviceProcessed,
    string Status,
    string? SupplierInvoiceNo,
    string? SupplierName,
    DateOnly? PurchaseDate,
    int LineCount,
    int UncertainLineCount,
    int UnmatchedLineCount,
    bool HasUncertainMatches,
    bool AllUncertainLinesResolved,
    decimal? ComputedTotalAmount,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ReviewedAt,
    DateTimeOffset? ConfirmedAt,
    Guid? PostedPurchaseInvoiceId,
    DateTimeOffset? RejectedAt,
    string? RejectionReason,
    uint RowVersion);

public sealed record PurchaseExtractionDraftDto(
    Guid Id,
    Guid BranchId,
    Guid SourceAttachmentId,
    DocumentAttachmentDto SourceAttachment,
    string ExtractionSource,
    string ExtractionEngine,
    string? ExtractionEngineVersion,
    bool OnDeviceProcessed,
    string Status,
    string ExtractedPayloadJson,
    string? ReviewedPayloadJson,
    string? RawOcrText,
    string? SupplierInvoiceNo,
    string? SupplierName,
    DateOnly? PurchaseDate,
    int LineCount,
    int UncertainLineCount,
    int UnmatchedLineCount,
    bool HasUncertainMatches,
    bool AllUncertainLinesResolved,
    decimal? ComputedTotalAmount,
    Guid CreatedByUserId,
    string? CreatedByDeviceId,
    string? OperationId,
    DateTimeOffset CreatedAt,
    Guid? ReviewedByUserId,
    string? ReviewedByDeviceId,
    DateTimeOffset? ReviewedAt,
    Guid? ConfirmedByUserId,
    string? ConfirmedByDeviceId,
    DateTimeOffset? ConfirmedAt,
    Guid? PostedPurchaseInvoiceId,
    Guid? RejectedByUserId,
    string? RejectedByDeviceId,
    DateTimeOffset? RejectedAt,
    string? RejectionReason,
    uint RowVersion);

public sealed record ConfirmPurchaseExtractionDraftResult(
    PurchaseExtractionDraftDto Draft,
    PurchaseInvoiceDto PurchaseInvoice);
