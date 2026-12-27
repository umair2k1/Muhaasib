using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Purchasing;

public static class PurchaseExtractionDraftStatus
{
    public const string DraftPendingReview = "DRAFT_PENDING_REVIEW";
    public const string ReviewedAwaitingConfirmation = "REVIEWED_AWAITING_CONFIRMATION";
    public const string ConfirmedPosted = "CONFIRMED_POSTED";
    public const string Rejected = "REJECTED";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        DraftPendingReview,
        ReviewedAwaitingConfirmation,
        ConfirmedPosted,
        Rejected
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

public static class PurchaseExtractionSource
{
    public const string OnDeviceOcr = "ON_DEVICE_OCR";

    public static bool TryNormalize(string? value, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var upper = value.Trim().ToUpperInvariant();
        if (!string.Equals(upper, OnDeviceOcr, StringComparison.Ordinal))
            return false;

        canonical = OnDeviceOcr;
        return true;
    }
}

/// <summary>
/// Persisted staging draft for on-device OCR/AI-extracted supplier invoices (§21, §9.4, §3.2).
/// Never posts directly to the ledger. Requires:
/// 1. Retention of an active encrypted source document attachment (#27),
/// 2. Explicit human review resolving all unmatched/uncertain lines (DRAFT_PENDING_REVIEW -> REVIEWED_AWAITING_CONFIRMATION),
/// 3. Explicit human confirmation matching computed total and line count (REVIEWED_AWAITING_CONFIRMATION -> CONFIRMED_POSTED).
/// Rows are never hard-deleted.
/// </summary>
public class PurchaseExtractionDraft
{
    public const int MaxExtractionSourceLength = 32;
    public const int MaxEngineNameLength = 64;
    public const int MaxEngineVersionLength = 32;
    public const int MaxStatusLength = 40;
    public const int MaxSupplierInvoiceNoLength = 100;
    public const int MaxSupplierNameLength = 200;
    public const int MaxRawOcrTextLength = 65536;
    public const int MaxDeviceIdLength = 128;
    public const int MaxOperationIdLength = 128;
    public const int MaxRejectionReasonLength = 500;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid SourceAttachmentId { get; private set; }
    public string ExtractionSource { get; private set; } = PurchaseExtractionSource.OnDeviceOcr;
    public string ExtractionEngine { get; private set; } = default!;
    public string? ExtractionEngineVersion { get; private set; }
    public bool OnDeviceProcessed { get; private set; }
    public string Status { get; private set; } = PurchaseExtractionDraftStatus.DraftPendingReview;

    public string ExtractedPayloadJson { get; private set; } = "{}";
    public string? ReviewedPayloadJson { get; private set; }
    public string? RawOcrText { get; private set; }

    public string? SupplierInvoiceNo { get; private set; }
    public string? SupplierName { get; private set; }
    public DateOnly? PurchaseDate { get; private set; }
    public int LineCount { get; private set; }
    public int UncertainLineCount { get; private set; }
    public int UnmatchedLineCount { get; private set; }
    public bool HasUncertainMatches { get; private set; }
    public bool AllUncertainLinesResolved { get; private set; }
    public decimal? ComputedTotalAmount { get; private set; }

    public Guid CreatedByUserId { get; private set; }
    public string? CreatedByDeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public Guid? ReviewedByUserId { get; private set; }
    public string? ReviewedByDeviceId { get; private set; }
    public DateTimeOffset? ReviewedAt { get; private set; }

    public Guid? ConfirmedByUserId { get; private set; }
    public string? ConfirmedByDeviceId { get; private set; }
    public DateTimeOffset? ConfirmedAt { get; private set; }
    public Guid? PostedPurchaseInvoiceId { get; private set; }

    public Guid? RejectedByUserId { get; private set; }
    public string? RejectedByDeviceId { get; private set; }
    public DateTimeOffset? RejectedAt { get; private set; }
    public string? RejectionReason { get; private set; }

    public uint RowVersion { get; private set; }

    private PurchaseExtractionDraft() { }

    public static PurchaseExtractionDraft Create(
        Guid id,
        Guid tenantId,
        Guid branchId,
        Guid sourceAttachmentId,
        string extractionSource,
        string extractionEngine,
        string? extractionEngineVersion,
        bool onDeviceProcessed,
        string extractedPayloadJson,
        string? rawOcrText,
        string? supplierInvoiceNo,
        string? supplierName,
        DateOnly? purchaseDate,
        int lineCount,
        int uncertainLineCount,
        int unmatchedLineCount,
        Guid createdByUserId,
        string? createdByDeviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Draft Id is required.", nameof(id));
        if (tenantId == Guid.Empty)
            throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "BranchId is required.");
        if (sourceAttachmentId == Guid.Empty)
            throw new DomainValidationException("extraction_source_attachment_required", "A retained source document attachment is required for every extraction draft.");
        if (createdByUserId == Guid.Empty)
            throw new ArgumentException("CreatedByUserId is required.", nameof(createdByUserId));

        if (!onDeviceProcessed)
        {
            throw new DomainValidationException(
                "extraction_must_be_on_device",
                "Invoice OCR/AI extraction must run on-device; third-party cloud extraction is not permitted.");
        }

        if (!PurchaseExtractionSource.TryNormalize(extractionSource, out var canonicalSource))
        {
            throw new DomainValidationException(
                "extraction_invalid_source",
                $"Unsupported extraction source '{extractionSource}'. Only ON_DEVICE_OCR is permitted.");
        }

        var engine = NormalizeRequired(extractionEngine, MaxEngineNameLength, "extraction_invalid_engine", "Extraction engine");
        var engineVersion = NormalizeOptional(extractionEngineVersion, MaxEngineVersionLength, "extraction_invalid_engine", "Extraction engine version");
        var payload = NormalizeRequiredJson(extractedPayloadJson, "extraction_invalid_payload", "Extracted payload");
        var normalizedRawText = NormalizeOptional(rawOcrText, MaxRawOcrTextLength, "extraction_invalid_payload", "Raw OCR text");
        var normalizedInvoiceNo = NormalizeOptional(supplierInvoiceNo, MaxSupplierInvoiceNoLength, "invalid_supplier_invoice_no", "Supplier invoice number");
        var normalizedSupplierName = NormalizeOptional(supplierName, MaxSupplierNameLength, "extraction_invalid_payload", "Supplier name");

        if (lineCount < 0)
            throw new DomainValidationException("extraction_invalid_payload", "Line count cannot be negative.");
        if (uncertainLineCount < 0 || uncertainLineCount > lineCount)
            throw new DomainValidationException("extraction_invalid_payload", "Uncertain line count must be between 0 and line count.");
        if (unmatchedLineCount < 0 || unmatchedLineCount > lineCount)
            throw new DomainValidationException("extraction_invalid_payload", "Unmatched line count must be between 0 and line count.");

        return new PurchaseExtractionDraft
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            SourceAttachmentId = sourceAttachmentId,
            ExtractionSource = canonicalSource,
            ExtractionEngine = engine,
            ExtractionEngineVersion = engineVersion,
            OnDeviceProcessed = true,
            Status = PurchaseExtractionDraftStatus.DraftPendingReview,
            ExtractedPayloadJson = payload,
            RawOcrText = normalizedRawText,
            SupplierInvoiceNo = normalizedInvoiceNo,
            SupplierName = normalizedSupplierName,
            PurchaseDate = purchaseDate,
            LineCount = lineCount,
            UncertainLineCount = uncertainLineCount,
            UnmatchedLineCount = unmatchedLineCount,
            HasUncertainMatches = uncertainLineCount > 0 || unmatchedLineCount > 0,
            AllUncertainLinesResolved = false,
            CreatedByUserId = createdByUserId,
            CreatedByDeviceId = NormalizeOptionalTruncate(createdByDeviceId, MaxDeviceIdLength),
            OperationId = NormalizeOptionalTruncate(operationId, MaxOperationIdLength),
            CreatedAt = createdAt
        };
    }

    public static PurchaseExtractionDraft Rehydrate(
        Guid id,
        Guid tenantId,
        Guid branchId,
        Guid sourceAttachmentId,
        string extractionSource,
        string extractionEngine,
        string? extractionEngineVersion,
        bool onDeviceProcessed,
        string status,
        string extractedPayloadJson,
        string? reviewedPayloadJson,
        string? rawOcrText,
        string? supplierInvoiceNo,
        string? supplierName,
        DateOnly? purchaseDate,
        int lineCount,
        int uncertainLineCount,
        int unmatchedLineCount,
        bool hasUncertainMatches,
        bool allUncertainLinesResolved,
        decimal? computedTotalAmount,
        Guid createdByUserId,
        string? createdByDeviceId,
        string? operationId,
        DateTimeOffset createdAt,
        Guid? reviewedByUserId,
        string? reviewedByDeviceId,
        DateTimeOffset? reviewedAt,
        Guid? confirmedByUserId,
        string? confirmedByDeviceId,
        DateTimeOffset? confirmedAt,
        Guid? postedPurchaseInvoiceId,
        Guid? rejectedByUserId,
        string? rejectedByDeviceId,
        DateTimeOffset? rejectedAt,
        string? rejectionReason)
    {
        if (!PurchaseExtractionDraftStatus.TryNormalize(status, out var canonicalStatus))
            throw new DomainValidationException("invalid_extraction_draft_record", $"Invalid extraction draft status '{status}'.");

        var draft = Create(
            id, tenantId, branchId, sourceAttachmentId, extractionSource, extractionEngine,
            extractionEngineVersion, onDeviceProcessed, extractedPayloadJson, rawOcrText,
            supplierInvoiceNo, supplierName, purchaseDate, lineCount, uncertainLineCount,
            unmatchedLineCount, createdByUserId, createdByDeviceId, operationId, createdAt);

        draft.HasUncertainMatches = hasUncertainMatches;

        switch (canonicalStatus)
        {
            case PurchaseExtractionDraftStatus.DraftPendingReview:
                if (reviewedPayloadJson is not null || reviewedByUserId.HasValue || reviewedAt.HasValue
                    || confirmedByUserId.HasValue || confirmedAt.HasValue || postedPurchaseInvoiceId.HasValue
                    || rejectedByUserId.HasValue || rejectedAt.HasValue || rejectionReason is not null
                    || allUncertainLinesResolved || computedTotalAmount.HasValue)
                {
                    throw new DomainValidationException("invalid_extraction_draft_record", "Pending extraction draft cannot carry review, confirmation, or rejection evidence.");
                }
                return draft;

            case PurchaseExtractionDraftStatus.ReviewedAwaitingConfirmation:
                EnsureReviewEvidence(reviewedPayloadJson, reviewedByUserId, reviewedAt, allUncertainLinesResolved, computedTotalAmount, lineCount);
                if (confirmedByUserId.HasValue || confirmedAt.HasValue || postedPurchaseInvoiceId.HasValue
                    || rejectedByUserId.HasValue || rejectedAt.HasValue || rejectionReason is not null)
                {
                    throw new DomainValidationException("invalid_extraction_draft_record", "Reviewed draft cannot carry confirmation or rejection evidence.");
                }
                draft.Status = canonicalStatus;
                draft.ReviewedPayloadJson = reviewedPayloadJson;
                draft.ReviewedByUserId = reviewedByUserId;
                draft.ReviewedByDeviceId = NormalizeOptionalTruncate(reviewedByDeviceId, MaxDeviceIdLength);
                draft.ReviewedAt = reviewedAt;
                draft.AllUncertainLinesResolved = true;
                draft.ComputedTotalAmount = Money.Round2(computedTotalAmount!.Value);
                return draft;

            case PurchaseExtractionDraftStatus.ConfirmedPosted:
                EnsureReviewEvidence(reviewedPayloadJson, reviewedByUserId, reviewedAt, allUncertainLinesResolved, computedTotalAmount, lineCount);
                if (!confirmedByUserId.HasValue || confirmedByUserId.Value == Guid.Empty
                    || !confirmedAt.HasValue
                    || !postedPurchaseInvoiceId.HasValue || postedPurchaseInvoiceId.Value == Guid.Empty)
                {
                    throw new DomainValidationException("invalid_extraction_draft_record", "Confirmed extraction draft must carry confirmation actor, timestamp, and posted invoice ID.");
                }
                if (rejectedByUserId.HasValue || rejectedAt.HasValue || rejectionReason is not null)
                {
                    throw new DomainValidationException("invalid_extraction_draft_record", "Confirmed extraction draft cannot carry rejection evidence.");
                }
                draft.Status = canonicalStatus;
                draft.ReviewedPayloadJson = reviewedPayloadJson;
                draft.ReviewedByUserId = reviewedByUserId;
                draft.ReviewedByDeviceId = NormalizeOptionalTruncate(reviewedByDeviceId, MaxDeviceIdLength);
                draft.ReviewedAt = reviewedAt;
                draft.AllUncertainLinesResolved = true;
                draft.ComputedTotalAmount = Money.Round2(computedTotalAmount!.Value);
                draft.ConfirmedByUserId = confirmedByUserId;
                draft.ConfirmedByDeviceId = NormalizeOptionalTruncate(confirmedByDeviceId, MaxDeviceIdLength);
                draft.ConfirmedAt = confirmedAt;
                draft.PostedPurchaseInvoiceId = postedPurchaseInvoiceId;
                return draft;

            case PurchaseExtractionDraftStatus.Rejected:
                if (!rejectedByUserId.HasValue || rejectedByUserId.Value == Guid.Empty
                    || !rejectedAt.HasValue
                    || string.IsNullOrWhiteSpace(rejectionReason))
                {
                    throw new DomainValidationException("invalid_extraction_draft_record", "Rejected extraction draft must carry actor, timestamp, and reason.");
                }
                if (confirmedByUserId.HasValue || confirmedAt.HasValue || postedPurchaseInvoiceId.HasValue)
                {
                    throw new DomainValidationException("invalid_extraction_draft_record", "Rejected extraction draft cannot carry confirmation or posted invoice evidence.");
                }
                draft.Status = canonicalStatus;
                draft.ReviewedPayloadJson = reviewedPayloadJson;
                draft.ReviewedByUserId = reviewedByUserId;
                draft.ReviewedByDeviceId = NormalizeOptionalTruncate(reviewedByDeviceId, MaxDeviceIdLength);
                draft.ReviewedAt = reviewedAt;
                draft.AllUncertainLinesResolved = allUncertainLinesResolved;
                draft.ComputedTotalAmount = computedTotalAmount.HasValue ? Money.Round2(computedTotalAmount.Value) : null;
                draft.RejectedByUserId = rejectedByUserId;
                draft.RejectedByDeviceId = NormalizeOptionalTruncate(rejectedByDeviceId, MaxDeviceIdLength);
                draft.RejectedAt = rejectedAt;
                draft.RejectionReason = NormalizeRequired(rejectionReason, MaxRejectionReasonLength, "extraction_rejection_reason_required", "Rejection reason");
                return draft;

            default:
                throw new DomainValidationException("invalid_extraction_draft_record", $"Unsupported extraction draft status '{canonicalStatus}'.");
        }
    }

    public void ApplyReview(
        string reviewedPayloadJson,
        string? supplierInvoiceNo,
        string? supplierName,
        DateOnly purchaseDate,
        int lineCount,
        decimal computedTotalAmount,
        Guid reviewedByUserId,
        string? reviewedByDeviceId,
        DateTimeOffset reviewedAt)
    {
        if (Status == PurchaseExtractionDraftStatus.ConfirmedPosted)
            throw new DomainException("extraction_draft_already_posted", "This extraction draft has already been confirmed and posted.");
        if (Status == PurchaseExtractionDraftStatus.Rejected)
            throw new DomainValidationException("extraction_draft_rejected", "Rejected extraction drafts cannot be reviewed or posted.");
        if (reviewedByUserId == Guid.Empty)
            throw new ArgumentException("ReviewedByUserId is required.", nameof(reviewedByUserId));
        if (lineCount < 1)
            throw new DomainValidationException("purchase_lines_required", "A reviewed purchase draft must contain at least one line item.");

        var roundedTotal = Money.Round2(computedTotalAmount);
        if (roundedTotal < 0m)
            throw new DomainValidationException("invalid_landed_cost", "Computed invoice total cannot be negative.");

        ReviewedPayloadJson = NormalizeRequiredJson(reviewedPayloadJson, "extraction_invalid_payload", "Reviewed payload");
        SupplierInvoiceNo = NormalizeOptional(supplierInvoiceNo, MaxSupplierInvoiceNoLength, "invalid_supplier_invoice_no", "Supplier invoice number");
        SupplierName = NormalizeOptional(supplierName, MaxSupplierNameLength, "extraction_invalid_payload", "Supplier name");
        PurchaseDate = purchaseDate;
        LineCount = lineCount;
        UncertainLineCount = 0;
        UnmatchedLineCount = 0;
        AllUncertainLinesResolved = true;
        ComputedTotalAmount = roundedTotal;
        ReviewedByUserId = reviewedByUserId;
        ReviewedByDeviceId = NormalizeOptionalTruncate(reviewedByDeviceId, MaxDeviceIdLength);
        ReviewedAt = reviewedAt;
        Status = PurchaseExtractionDraftStatus.ReviewedAwaitingConfirmation;
    }

    public void ConfirmAndPost(
        bool humanConfirmed,
        int confirmedLineCount,
        decimal confirmedTotalAmount,
        Guid postedPurchaseInvoiceId,
        Guid confirmedByUserId,
        string? confirmedByDeviceId,
        DateTimeOffset confirmedAt)
    {
        EnsureReadyToConfirm(humanConfirmed, confirmedLineCount, confirmedTotalAmount);

        if (postedPurchaseInvoiceId == Guid.Empty)
            throw new ArgumentException("PostedPurchaseInvoiceId is required.", nameof(postedPurchaseInvoiceId));
        if (confirmedByUserId == Guid.Empty)
            throw new ArgumentException("ConfirmedByUserId is required.", nameof(confirmedByUserId));

        Status = PurchaseExtractionDraftStatus.ConfirmedPosted;
        PostedPurchaseInvoiceId = postedPurchaseInvoiceId;
        ConfirmedByUserId = confirmedByUserId;
        ConfirmedByDeviceId = NormalizeOptionalTruncate(confirmedByDeviceId, MaxDeviceIdLength);
        ConfirmedAt = confirmedAt;
    }

    public void EnsureReadyToConfirm(
        bool humanConfirmed,
        int confirmedLineCount,
        decimal confirmedTotalAmount)
    {
        if (Status == PurchaseExtractionDraftStatus.ConfirmedPosted)
            throw new DomainException("extraction_draft_already_posted", "This extraction draft has already been confirmed and posted.");
        if (Status == PurchaseExtractionDraftStatus.Rejected)
            throw new DomainValidationException("extraction_draft_rejected", "Rejected extraction drafts cannot be posted.");
        if (Status != PurchaseExtractionDraftStatus.ReviewedAwaitingConfirmation
            || !AllUncertainLinesResolved
            || string.IsNullOrWhiteSpace(ReviewedPayloadJson)
            || !ComputedTotalAmount.HasValue
            || !ReviewedByUserId.HasValue
            || !ReviewedAt.HasValue)
        {
            throw new DomainValidationException(
                "extraction_review_required",
                "AI-extracted draft must be explicitly reviewed and saved before confirmation and posting.");
        }
        if (!humanConfirmed)
        {
            throw new DomainValidationException(
                "extraction_human_confirmation_required",
                "Explicit human confirmation (humanConfirmed=true) is required to post an AI-extracted purchase draft.");
        }
        if (confirmedLineCount != LineCount)
        {
            throw new DomainValidationException(
                "extraction_confirmation_mismatch",
                $"Confirmed line count ({confirmedLineCount}) does not match reviewed draft line count ({LineCount}).");
        }
        if (Money.Round2(confirmedTotalAmount) != ComputedTotalAmount.Value)
        {
            throw new DomainValidationException(
                "extraction_confirmation_mismatch",
                $"Confirmed total ({Money.Round2(confirmedTotalAmount):F2}) does not match reviewed draft total ({ComputedTotalAmount.Value:F2}).");
        }
    }

    public void Reject(
        Guid rejectedByUserId,
        string? rejectedByDeviceId,
        DateTimeOffset rejectedAt,
        string reason)
    {
        if (Status == PurchaseExtractionDraftStatus.ConfirmedPosted)
            throw new DomainException("extraction_draft_already_posted", "A posted extraction draft cannot be rejected.");
        if (Status == PurchaseExtractionDraftStatus.Rejected)
            throw new DomainValidationException("extraction_draft_rejected", "This extraction draft has already been rejected.");
        if (rejectedByUserId == Guid.Empty)
            throw new ArgumentException("RejectedByUserId is required.", nameof(rejectedByUserId));

        Status = PurchaseExtractionDraftStatus.Rejected;
        RejectedByUserId = rejectedByUserId;
        RejectedByDeviceId = NormalizeOptionalTruncate(rejectedByDeviceId, MaxDeviceIdLength);
        RejectedAt = rejectedAt;
        RejectionReason = NormalizeRequired(reason, MaxRejectionReasonLength, "extraction_rejection_reason_required", "Rejection reason");
    }

    private static void EnsureReviewEvidence(
        string? reviewedPayloadJson,
        Guid? reviewedByUserId,
        DateTimeOffset? reviewedAt,
        bool allUncertainLinesResolved,
        decimal? computedTotalAmount,
        int lineCount)
    {
        if (string.IsNullOrWhiteSpace(reviewedPayloadJson)
            || !reviewedByUserId.HasValue || reviewedByUserId.Value == Guid.Empty
            || !reviewedAt.HasValue
            || !allUncertainLinesResolved
            || !computedTotalAmount.HasValue
            || computedTotalAmount.Value < 0m
            || lineCount < 1)
        {
            throw new DomainValidationException(
                "invalid_extraction_draft_record",
                "Reviewed or posted extraction drafts must carry complete review evidence, resolved matches, and a valid total.");
        }
    }

    private static string NormalizeRequiredJson(string? json, string errorCode, string label)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new DomainValidationException(errorCode, $"{label} is required.");
        if (json.Contains('\0'))
            throw new DomainValidationException(errorCode, $"{label} cannot contain NUL characters.");
        return json.Trim();
    }

    private static string NormalizeRequired(string? value, int maxLength, string errorCode, string label)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new DomainValidationException(errorCode, $"{label} is required.");
        if (value.Contains('\0'))
            throw new DomainValidationException(errorCode, $"{label} cannot contain NUL characters.");

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
            throw new DomainValidationException(errorCode, $"{label} cannot exceed {maxLength} characters.");
        return trimmed;
    }

    private static string? NormalizeOptional(string? value, int maxLength, string errorCode, string label)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        if (value.Contains('\0'))
            throw new DomainValidationException(errorCode, $"{label} cannot contain NUL characters.");

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
            throw new DomainValidationException(errorCode, $"{label} cannot exceed {maxLength} characters.");
        return trimmed;
    }

    private static string? NormalizeOptionalTruncate(string? value, int maxLength)
    {
        var normalized = AttributionNormalizer.Normalize(value);
        if (normalized is null)
            return null;
        return normalized.Length <= maxLength ? normalized : normalized[..maxLength];
    }
}
