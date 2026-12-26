using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tax;

namespace Muhaasib.Domain.Purchasing;

public class PurchaseInvoice
{
    private readonly List<Purchase> _lines = new();

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid? SupplierId { get; private set; }
    public string? SupplierName { get; private set; }
    public string? SupplierPhone { get; private set; }
    public string? SupplierAddress { get; private set; }
    public string? SupplierGstin { get; private set; }
    public string? SellerName { get; private set; }
    public string? SellerPhone { get; private set; }
    public string? SellerAddress { get; private set; }
    public string? SupplierInvoiceNo { get; private set; }
    public string? NormalizedSupplierInvoiceNo { get; private set; }
    public string FinancialYear { get; private set; } = string.Empty;
    public DateOnly PurchaseDate { get; private set; }
    public string DocumentClassification { get; private set; } = PurchaseDocumentClassification.Unbilled;
    public string? PlaceOfSupplyStateCode { get; private set; }
    public bool IsInterState { get; private set; }
    public Guid? ImportBatchId { get; private set; }

    public decimal Subtotal { get; private set; }
    public decimal LineDiscountTotal { get; private set; }
    public decimal Freight { get; private set; }
    public decimal PurchaseDiscount { get; private set; }
    public decimal NonCreditableTax { get; private set; }
    public decimal OtherAdjustments { get; private set; }
    public decimal CreditableTaxTotal { get; private set; }
    public decimal LineNonCreditableTaxTotal { get; private set; }
    public decimal NonCreditableTaxTotal { get; private set; }
    public decimal TotalTax { get; private set; }
    public decimal TotalCgst { get; private set; }
    public decimal TotalSgst { get; private set; }
    public decimal TotalIgst { get; private set; }
    public decimal TotalLandedCost { get; private set; }
    public decimal TotalAmount { get; private set; }
    public decimal? PrintedBillTotal { get; private set; }
    public decimal? RoundOffVariance { get; private set; }

    public decimal AmountPaid { get; private set; }
    public decimal OutstandingAmount { get; private set; }
    public string PaymentMode { get; private set; } = SupplierPaymentMode.Credit;
    public Guid? PaymentAccountId { get; private set; }
    public Guid? SupplierPaymentApprovalRequestId { get; private set; }

    public Guid? ReclassifiedByUserId { get; private set; }
    public DateTimeOffset? ReclassifiedAt { get; private set; }
    public string? ReclassificationReason { get; private set; }

    public Guid? DuplicateOverrideByUserId { get; private set; }
    public DateTimeOffset? DuplicateOverrideAt { get; private set; }
    public string? DuplicateOverrideReason { get; private set; }

    public Guid? SourceExtractionDraftId { get; private set; }
    public Guid? SourceAttachmentId { get; private set; }

    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public uint RowVersion { get; private set; }

    public IReadOnlyList<Purchase> Lines => _lines;

    private PurchaseInvoice() { }

    public static PurchaseInvoice Create(
        Guid tenantId,
        Guid branchId,
        DateOnly purchaseDate,
        Guid createdBy,
        IReadOnlyList<PurchaseInvoiceLineSpec> lineSpecs,
        Guid? supplierId = null,
        string? supplierName = null,
        string? supplierPhone = null,
        string? supplierAddress = null,
        string? supplierGstin = null,
        string? sellerName = null,
        string? sellerPhone = null,
        string? sellerAddress = null,
        string? supplierInvoiceNo = null,
        string? documentClassification = null,
        string? placeOfSupplyStateCode = null,
        bool isInterState = false,
        Guid? importBatchId = null,
        decimal freight = 0m,
        decimal purchaseDiscount = 0m,
        decimal nonCreditableTax = 0m,
        decimal otherAdjustments = 0m,
        decimal? printedBillTotal = null,
        decimal amountPaid = 0m,
        string? paymentMode = null,
        Guid? paymentAccountId = null,
        Guid? supplierPaymentApprovalRequestId = null,
        Guid? duplicateOverrideByUserId = null,
        DateTimeOffset? duplicateOverrideAt = null,
        string? duplicateOverrideReason = null,
        DateTimeOffset? createdAt = null,
        string? deviceId = null,
        string? operationId = null,
        bool mirrorSingleLinePaymentTerms = false,
        Guid? fixedHeaderId = null,
        Guid? sourceExtractionDraftId = null,
        Guid? sourceAttachmentId = null)
    {
        if (supplierPaymentApprovalRequestId == Guid.Empty)
            throw new DomainValidationException("invalid_approval_record", "Supplier payment approval request ID cannot be empty.");
        ValidateExtractionSourceLink(sourceExtractionDraftId, sourceAttachmentId);

        var trimmedInvoiceNo = PurchaseInvoiceAllocator.TrimSupplierInvoiceNo(supplierInvoiceNo);
        var normalizedInvoiceNo = PurchaseInvoiceAllocator.NormalizeSupplierInvoiceNo(trimmedInvoiceNo);
        var resolvedClassification = string.IsNullOrWhiteSpace(documentClassification)
            ? PurchaseDocumentClassification.DefaultForInvoiceNo(trimmedInvoiceNo)
            : PurchaseDocumentClassification.NormalizeOrThrow(documentClassification);

        if (string.Equals(resolvedClassification, PurchaseDocumentClassification.Invoiced, StringComparison.Ordinal)
            && trimmedInvoiceNo is null)
        {
            throw new DomainValidationException(
                "supplier_invoice_no_required",
                "Supplier invoice number is required when classifying a purchase invoice as INVOICED.");
        }

        var normalizedPlaceOfSupply = GstSupplyContext.NormalizeStateCode(placeOfSupplyStateCode);
        var (overrideUserId, overrideAt, overrideReason) =
            ValidateDuplicateOverride(duplicateOverrideByUserId, duplicateOverrideAt, duplicateOverrideReason);

        var (normalizedPrintedTotal, _) = ValidatePrintedBillTotal(printedBillTotal, 0m);

        var allocation = PurchaseInvoiceAllocator.Allocate(
            lineSpecs,
            freight,
            purchaseDiscount,
            nonCreditableTax,
            otherAdjustments,
            isInterState);

        var (_, roundOffVariance) = ValidatePrintedBillTotal(normalizedPrintedTotal, allocation.TotalAmount);

        var (normalizedTotal, normalizedPaid, normalizedOutstanding, normalizedMode) =
            ValidateAndResolvePaymentTerms(allocation.TotalAmount, amountPaid, paymentMode, paymentAccountId);

        var invoiceId = fixedHeaderId is { } id && id != Guid.Empty ? id : Guid.NewGuid();
        var now = createdAt ?? TimeProvider.System.GetUtcNow();
        var normDeviceId = AttributionNormalizer.Normalize(deviceId);
        var normOperationId = AttributionNormalizer.Normalize(operationId);
        var trimmedGstin = string.IsNullOrWhiteSpace(supplierGstin) ? null : supplierGstin.Trim().ToUpperInvariant();
        var fy = InvoiceNumberFormatter.FinancialYearLabel(purchaseDate);

        var invoice = new PurchaseInvoice
        {
            Id = invoiceId,
            TenantId = tenantId,
            BranchId = branchId,
            SupplierId = supplierId,
            SupplierName = supplierName,
            SupplierPhone = supplierPhone,
            SupplierAddress = supplierAddress,
            SupplierGstin = trimmedGstin,
            SellerName = sellerName,
            SellerPhone = sellerPhone,
            SellerAddress = sellerAddress,
            SupplierInvoiceNo = trimmedInvoiceNo,
            NormalizedSupplierInvoiceNo = normalizedInvoiceNo,
            FinancialYear = fy,
            PurchaseDate = purchaseDate,
            DocumentClassification = resolvedClassification,
            PlaceOfSupplyStateCode = normalizedPlaceOfSupply,
            IsInterState = isInterState,
            ImportBatchId = importBatchId,
            Subtotal = allocation.Subtotal,
            LineDiscountTotal = allocation.LineDiscountTotal,
            Freight = allocation.Freight,
            PurchaseDiscount = allocation.PurchaseDiscount,
            NonCreditableTax = allocation.HeaderNonCreditableTax,
            OtherAdjustments = allocation.OtherAdjustments,
            CreditableTaxTotal = allocation.CreditableTaxTotal,
            LineNonCreditableTaxTotal = allocation.LineNonCreditableTaxTotal,
            NonCreditableTaxTotal = allocation.NonCreditableTaxTotal,
            TotalTax = allocation.TotalTax,
            TotalCgst = allocation.TotalCgst,
            TotalSgst = allocation.TotalSgst,
            TotalIgst = allocation.TotalIgst,
            TotalLandedCost = allocation.TotalLandedCost,
            TotalAmount = normalizedTotal,
            PrintedBillTotal = normalizedPrintedTotal,
            RoundOffVariance = roundOffVariance,
            AmountPaid = normalizedPaid,
            OutstandingAmount = normalizedOutstanding,
            PaymentMode = normalizedMode,
            PaymentAccountId = paymentAccountId,
            SupplierPaymentApprovalRequestId = supplierPaymentApprovalRequestId,
            DuplicateOverrideByUserId = overrideUserId,
            DuplicateOverrideAt = overrideAt,
            DuplicateOverrideReason = overrideReason,
            SourceExtractionDraftId = sourceExtractionDraftId,
            SourceAttachmentId = sourceAttachmentId,
            CreatedBy = createdBy,
            CreatedAt = now,
            DeviceId = normDeviceId,
            OperationId = normOperationId
        };

        var mirrorTerms = mirrorSingleLinePaymentTerms && allocation.Lines.Count == 1;
        foreach (var line in allocation.Lines)
        {
            var lineId = mirrorTerms ? invoiceId : Guid.NewGuid();
            var entity = Purchase.CreateForInvoice(
                id: lineId,
                purchaseInvoiceId: invoiceId,
                lineNumber: line.LineNumber,
                tenantId: tenantId,
                branchId: branchId,
                allocated: line,
                supplierId: supplierId,
                supplierName: supplierName,
                supplierPhone: supplierPhone,
                supplierAddress: supplierAddress,
                sellerName: sellerName,
                sellerPhone: sellerPhone,
                sellerAddress: sellerAddress,
                supplierInvoiceNo: trimmedInvoiceNo,
                importBatchId: importBatchId,
                documentClassification: resolvedClassification,
                purchaseDate: purchaseDate,
                createdBy: createdBy,
                createdAt: now,
                deviceId: normDeviceId,
                operationId: normOperationId,
                amountPaid: mirrorTerms ? normalizedPaid : 0m,
                paymentMode: mirrorTerms ? normalizedMode : SupplierPaymentMode.Credit,
                paymentAccountId: mirrorTerms ? paymentAccountId : null,
                supplierPaymentApprovalRequestId: mirrorTerms ? supplierPaymentApprovalRequestId : null);

            invoice._lines.Add(entity);
        }

        return invoice;
    }

    public static PurchaseInvoice Rehydrate(
        Guid id,
        Guid tenantId,
        Guid branchId,
        Guid? supplierId,
        string? supplierName,
        string? supplierPhone,
        string? supplierAddress,
        string? supplierGstin,
        string? sellerName,
        string? sellerPhone,
        string? sellerAddress,
        string? supplierInvoiceNo,
        string? normalizedSupplierInvoiceNo,
        string? financialYear,
        DateOnly purchaseDate,
        string? documentClassification,
        string? placeOfSupplyStateCode,
        bool isInterState,
        Guid? importBatchId,
        decimal subtotal,
        decimal lineDiscountTotal,
        decimal freight,
        decimal purchaseDiscount,
        decimal nonCreditableTax,
        decimal otherAdjustments,
        decimal creditableTaxTotal,
        decimal lineNonCreditableTaxTotal,
        decimal nonCreditableTaxTotal,
        decimal totalTax,
        decimal totalCgst,
        decimal totalSgst,
        decimal totalIgst,
        decimal totalLandedCost,
        decimal totalAmount,
        decimal? printedBillTotal,
        decimal? roundOffVariance,
        decimal amountPaid,
        decimal outstandingAmount,
        string? paymentMode,
        Guid? paymentAccountId,
        Guid? supplierPaymentApprovalRequestId,
        Guid? reclassifiedByUserId,
        DateTimeOffset? reclassifiedAt,
        string? reclassificationReason,
        Guid? duplicateOverrideByUserId,
        DateTimeOffset? duplicateOverrideAt,
        string? duplicateOverrideReason,
        Guid createdBy,
        DateTimeOffset createdAt,
        string? deviceId = null,
        string? operationId = null,
        Guid? sourceExtractionDraftId = null,
        Guid? sourceAttachmentId = null)
    {
        if (supplierPaymentApprovalRequestId == Guid.Empty)
            throw new DomainValidationException("invalid_approval_record", "Supplier payment approval request ID cannot be empty.");
        ValidateExtractionSourceLink(sourceExtractionDraftId, sourceAttachmentId);

        var trimmedInvoiceNo = PurchaseInvoiceAllocator.TrimSupplierInvoiceNo(supplierInvoiceNo);
        var resolvedNormNo = string.IsNullOrWhiteSpace(normalizedSupplierInvoiceNo)
            ? PurchaseInvoiceAllocator.NormalizeSupplierInvoiceNo(trimmedInvoiceNo)
            : PurchaseInvoiceAllocator.NormalizeSupplierInvoiceNo(normalizedSupplierInvoiceNo);
        var resolvedClassification = string.IsNullOrWhiteSpace(documentClassification)
            ? PurchaseDocumentClassification.DefaultForInvoiceNo(trimmedInvoiceNo)
            : PurchaseDocumentClassification.NormalizeOrThrow(documentClassification);

        if (string.Equals(resolvedClassification, PurchaseDocumentClassification.Invoiced, StringComparison.Ordinal)
            && trimmedInvoiceNo is null)
        {
            throw new DomainValidationException(
                "supplier_invoice_no_required",
                "Supplier invoice number is required when classifying a purchase invoice as INVOICED.");
        }

        var (overrideUserId, overrideAt, overrideReason) =
            ValidateDuplicateOverride(duplicateOverrideByUserId, duplicateOverrideAt, duplicateOverrideReason);

        var (normalizedTotal, normalizedPaid, computedOutstanding, normalizedMode) =
            ValidateAndResolvePaymentTerms(totalAmount, amountPaid, paymentMode, paymentAccountId);

        if (Money.Round2(outstandingAmount) != computedOutstanding)
        {
            throw new DomainValidationException(
                "invalid_outstanding_amount",
                "Outstanding amount must equal total amount minus amount paid.");
        }

        var (normalizedPrintedTotal, computedVariance) = ValidatePrintedBillTotal(printedBillTotal, normalizedTotal);
        if (roundOffVariance.HasValue && normalizedPrintedTotal.HasValue && Money.Round2(roundOffVariance.Value) != computedVariance)
        {
            throw new DomainValidationException(
                "invalid_printed_bill_total",
                "Round-off variance must equal printed bill total minus invoice total.");
        }

        return new PurchaseInvoice
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            SupplierId = supplierId,
            SupplierName = supplierName,
            SupplierPhone = supplierPhone,
            SupplierAddress = supplierAddress,
            SupplierGstin = string.IsNullOrWhiteSpace(supplierGstin) ? null : supplierGstin.Trim().ToUpperInvariant(),
            SellerName = sellerName,
            SellerPhone = sellerPhone,
            SellerAddress = sellerAddress,
            SupplierInvoiceNo = trimmedInvoiceNo,
            NormalizedSupplierInvoiceNo = resolvedNormNo,
            FinancialYear = string.IsNullOrWhiteSpace(financialYear)
                ? InvoiceNumberFormatter.FinancialYearLabel(purchaseDate)
                : financialYear.Trim(),
            PurchaseDate = purchaseDate,
            DocumentClassification = resolvedClassification,
            PlaceOfSupplyStateCode = GstSupplyContext.NormalizeStateCode(placeOfSupplyStateCode),
            IsInterState = isInterState,
            ImportBatchId = importBatchId,
            Subtotal = Money.Round2(subtotal),
            LineDiscountTotal = Money.Round2(lineDiscountTotal),
            Freight = Money.Round2(freight),
            PurchaseDiscount = Money.Round2(purchaseDiscount),
            NonCreditableTax = Money.Round2(nonCreditableTax),
            OtherAdjustments = Money.Round2(otherAdjustments),
            CreditableTaxTotal = Money.Round2(creditableTaxTotal),
            LineNonCreditableTaxTotal = Money.Round2(lineNonCreditableTaxTotal),
            NonCreditableTaxTotal = Money.Round2(nonCreditableTaxTotal),
            TotalTax = Money.Round2(totalTax),
            TotalCgst = Money.Round2(totalCgst),
            TotalSgst = Money.Round2(totalSgst),
            TotalIgst = Money.Round2(totalIgst),
            TotalLandedCost = Money.Round2(totalLandedCost),
            TotalAmount = normalizedTotal,
            PrintedBillTotal = normalizedPrintedTotal,
            RoundOffVariance = computedVariance,
            AmountPaid = normalizedPaid,
            OutstandingAmount = computedOutstanding,
            PaymentMode = normalizedMode,
            PaymentAccountId = paymentAccountId,
            SupplierPaymentApprovalRequestId = supplierPaymentApprovalRequestId,
            ReclassifiedByUserId = reclassifiedByUserId,
            ReclassifiedAt = reclassifiedAt,
            ReclassificationReason = string.IsNullOrWhiteSpace(reclassificationReason) ? null : reclassificationReason.Trim(),
            DuplicateOverrideByUserId = overrideUserId,
            DuplicateOverrideAt = overrideAt,
            DuplicateOverrideReason = overrideReason,
            SourceExtractionDraftId = sourceExtractionDraftId,
            SourceAttachmentId = sourceAttachmentId,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId)
        };
    }

    public void AttachSupplierPaymentApproval(Guid approvalRequestId, bool mirrorToSingleLine = false)
    {
        if (approvalRequestId == Guid.Empty)
            throw new DomainValidationException("invalid_approval_record", "Supplier payment approval request ID cannot be empty.");

        SupplierPaymentApprovalRequestId = approvalRequestId;
        if (mirrorToSingleLine && _lines.Count == 1)
        {
            _lines[0].SetSupplierPaymentApproval(approvalRequestId);
        }
    }

    public void ReclassifyToInvoiced(
        string supplierInvoiceNo,
        Guid reclassifiedByUserId,
        DateTimeOffset reclassifiedAt,
        string reason,
        Guid? duplicateOverrideByUserId = null,
        DateTimeOffset? duplicateOverrideAt = null,
        string? duplicateOverrideReason = null)
    {
        if (string.Equals(DocumentClassification, PurchaseDocumentClassification.Invoiced, StringComparison.Ordinal))
        {
            throw new DomainValidationException(
                "purchase_already_invoiced",
                "This purchase invoice is already classified as INVOICED.");
        }

        var trimmedInvoiceNo = PurchaseInvoiceAllocator.TrimSupplierInvoiceNo(supplierInvoiceNo)
            ?? throw new DomainValidationException(
                "supplier_invoice_no_required",
                "Supplier invoice number is required when reclassifying an UNBILLED purchase invoice to INVOICED.");

        if (reclassifiedByUserId == Guid.Empty)
            throw new ArgumentException("ReclassifiedByUserId is required.", nameof(reclassifiedByUserId));

        var trimmedReason = ValidateReason(reason, "reclassification_reason_required", "invalid_reclassification_reason", "Reclassification");
        var (overrideUserId, overrideAt, overrideReason) =
            ValidateDuplicateOverride(duplicateOverrideByUserId, duplicateOverrideAt, duplicateOverrideReason);

        SupplierInvoiceNo = trimmedInvoiceNo;
        NormalizedSupplierInvoiceNo = PurchaseInvoiceAllocator.NormalizeSupplierInvoiceNo(trimmedInvoiceNo);
        DocumentClassification = PurchaseDocumentClassification.Invoiced;
        ReclassifiedByUserId = reclassifiedByUserId;
        ReclassifiedAt = reclassifiedAt;
        ReclassificationReason = trimmedReason;

        if (overrideUserId.HasValue)
        {
            DuplicateOverrideByUserId = overrideUserId;
            DuplicateOverrideAt = overrideAt;
            DuplicateOverrideReason = overrideReason;
        }

        foreach (var line in _lines)
        {
            line.SyncClassificationFromInvoice(trimmedInvoiceNo, reclassifiedByUserId, reclassifiedAt, trimmedReason);
        }
    }

    public static (decimal? PrintedBillTotal, decimal? RoundOffVariance) ValidatePrintedBillTotal(
        decimal? printedBillTotal,
        decimal computedTotal)
    {
        if (!printedBillTotal.HasValue)
            return (null, null);

        var rounded = Money.Round2(printedBillTotal.Value);
        if (rounded < 0m)
        {
            throw new DomainValidationException(
                "invalid_printed_bill_total",
                "Printed bill total cannot be negative.");
        }

        return (rounded, Money.Round2(rounded - Money.Round2(computedTotal)));
    }

    internal static (Guid? UserId, DateTimeOffset? At, string? Reason) ValidateDuplicateOverride(
        Guid? userId,
        DateTimeOffset? at,
        string? reason)
    {
        if (!userId.HasValue && !at.HasValue && string.IsNullOrWhiteSpace(reason))
            return (null, null, null);

        if (!userId.HasValue || userId.Value == Guid.Empty)
        {
            throw new DomainValidationException(
                "duplicate_override_reason_required",
                "Owner user attribution is required when overriding a duplicate supplier invoice.");
        }

        if (!at.HasValue)
        {
            throw new DomainValidationException(
                "duplicate_override_reason_required",
                "Override timestamp is required when overriding a duplicate supplier invoice.");
        }

        var trimmedReason = ValidateReason(
            reason,
            "duplicate_override_reason_required",
            "invalid_duplicate_override_reason",
            "Duplicate override");

        return (userId.Value, at.Value, trimmedReason);
    }

    internal static void ValidateExtractionSourceLink(Guid? sourceExtractionDraftId, Guid? sourceAttachmentId)
    {
        if (!sourceExtractionDraftId.HasValue && !sourceAttachmentId.HasValue)
            return;

        if (!sourceExtractionDraftId.HasValue || sourceExtractionDraftId.Value == Guid.Empty
            || !sourceAttachmentId.HasValue || sourceAttachmentId.Value == Guid.Empty)
        {
            throw new DomainValidationException(
                "invalid_extraction_source_link",
                "Extraction draft ID and retained source attachment ID must both be provided and non-empty.");
        }
    }

    public static string ValidateReason(string? reason, string requiredCode, string invalidCode, string label)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainValidationException(
                requiredCode,
                $"{label} reason is required.");
        }

        var trimmed = reason.Trim();
        if (trimmed.Contains('\0'))
        {
            throw new DomainValidationException(
                invalidCode,
                $"{label} reason cannot contain NUL characters.");
        }

        if (trimmed.Length > 500)
        {
            throw new DomainValidationException(
                invalidCode,
                $"{label} reason cannot exceed 500 characters.");
        }

        return trimmed;
    }

    public static (decimal TotalAmount, decimal AmountPaid, decimal OutstandingAmount, string PaymentMode)
        ValidateAndResolvePaymentTerms(
            decimal totalAmount,
            decimal amountPaid,
            string? paymentMode,
            Guid? paymentAccountId)
    {
        if (paymentAccountId == Guid.Empty)
            throw new DomainValidationException("invalid_payment_account_id", "Payment account ID cannot be empty.");

        var normalizedTotal = Money.Round2(totalAmount);
        var normalizedPaid = Money.Round2(amountPaid);

        if (normalizedTotal < 0m)
            throw new DomainValidationException("invalid_landed_cost", "Total purchase amount cannot be negative.");

        if (normalizedPaid < 0m)
            throw new DomainValidationException("invalid_payment_amount", "Amount paid cannot be negative.");

        if (normalizedPaid > normalizedTotal)
            throw new DomainValidationException("payment_exceeds_total", "Amount paid cannot exceed total purchase amount.");

        string resolvedMode;
        if (string.IsNullOrWhiteSpace(paymentMode))
        {
            if (normalizedPaid > 0m)
            {
                throw new DomainValidationException(
                    "invalid_payment_mode",
                    "Payment mode is required when amount paid is greater than zero.");
            }

            resolvedMode = SupplierPaymentMode.Credit;
        }
        else
        {
            if (!SupplierPaymentMode.IsValid(paymentMode))
            {
                throw new DomainValidationException(
                    "invalid_payment_mode",
                    $"Unknown supplier payment mode '{paymentMode}'.");
            }

            resolvedMode = SupplierPaymentMode.Normalize(paymentMode);

            if (normalizedPaid > 0m && string.Equals(resolvedMode, SupplierPaymentMode.Credit, StringComparison.Ordinal))
            {
                throw new DomainValidationException(
                    "invalid_payment_mode",
                    "Credit mode cannot be used when amount paid is greater than zero.");
            }

            if (normalizedPaid == 0m && !string.Equals(resolvedMode, SupplierPaymentMode.Credit, StringComparison.Ordinal))
            {
                throw new DomainValidationException(
                    "invalid_payment_mode",
                    "Payment mode must be Credit when amount paid is zero.");
            }
        }

        var outstanding = Money.Round2(normalizedTotal - normalizedPaid);
        return (normalizedTotal, normalizedPaid, outstanding, resolvedMode);
    }
}
