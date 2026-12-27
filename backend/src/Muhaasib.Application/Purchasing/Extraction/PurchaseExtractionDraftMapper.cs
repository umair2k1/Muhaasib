using Muhaasib.Application.Documents;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Purchasing;

namespace Muhaasib.Application.Purchasing.Extraction;

internal static class PurchaseExtractionDraftMapper
{
    public static PurchaseExtractionDraftSummaryDto ToSummaryDto(PurchaseExtractionDraft d) => new(
        d.Id,
        d.BranchId,
        d.SourceAttachmentId,
        d.ExtractionSource,
        d.ExtractionEngine,
        d.OnDeviceProcessed,
        d.Status,
        d.SupplierInvoiceNo,
        d.SupplierName,
        d.PurchaseDate,
        d.LineCount,
        d.UncertainLineCount,
        d.UnmatchedLineCount,
        d.HasUncertainMatches,
        d.AllUncertainLinesResolved,
        d.ComputedTotalAmount,
        d.CreatedByUserId,
        d.CreatedAt,
        d.ReviewedAt,
        d.ConfirmedAt,
        d.PostedPurchaseInvoiceId,
        d.RejectedAt,
        d.RejectionReason,
        d.RowVersion);

    public static PurchaseExtractionDraftDto ToDto(PurchaseExtractionDraft d, DocumentAttachment sourceAttachment) => new(
        d.Id,
        d.BranchId,
        d.SourceAttachmentId,
        DocumentStorageHelper.ToDto(sourceAttachment),
        d.ExtractionSource,
        d.ExtractionEngine,
        d.ExtractionEngineVersion,
        d.OnDeviceProcessed,
        d.Status,
        d.ExtractedPayloadJson,
        d.ReviewedPayloadJson,
        d.RawOcrText,
        d.SupplierInvoiceNo,
        d.SupplierName,
        d.PurchaseDate,
        d.LineCount,
        d.UncertainLineCount,
        d.UnmatchedLineCount,
        d.HasUncertainMatches,
        d.AllUncertainLinesResolved,
        d.ComputedTotalAmount,
        d.CreatedByUserId,
        d.CreatedByDeviceId,
        d.OperationId,
        d.CreatedAt,
        d.ReviewedByUserId,
        d.ReviewedByDeviceId,
        d.ReviewedAt,
        d.ConfirmedByUserId,
        d.ConfirmedByDeviceId,
        d.ConfirmedAt,
        d.PostedPurchaseInvoiceId,
        d.RejectedByUserId,
        d.RejectedByDeviceId,
        d.RejectedAt,
        d.RejectionReason,
        d.RowVersion);
}
