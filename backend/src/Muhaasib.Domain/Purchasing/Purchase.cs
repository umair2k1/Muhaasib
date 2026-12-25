using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Domain.Purchasing;

public class Purchase
{
    public Guid Id { get; private set; }
    public Guid PurchaseInvoiceId { get; private set; }
    public int LineNumber { get; private set; } = 1;
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid? ProductVariantId { get; private set; }
    public decimal Qty { get; private set; }
    public decimal PurchaseRate { get; private set; }
    public decimal LineDiscount { get; private set; }
    public decimal LineSubtotal { get; private set; }
    public string? HsnCode { get; private set; }
    public decimal GstRate { get; private set; }
    public bool IsTaxCreditable { get; private set; } = true;
    public decimal Cgst { get; private set; }
    public decimal Sgst { get; private set; }
    public decimal Igst { get; private set; }
    public decimal CreditableTax { get; private set; }
    public decimal LineNonCreditableTax { get; private set; }
    public decimal AllocatedNonCreditableTax { get; private set; }
    public decimal Freight { get; private set; }
    public decimal PurchaseDiscount { get; private set; }
    public decimal NonCreditableTax { get; private set; }
    public decimal OtherAdjustments { get; private set; }
    public decimal TotalLandedCost { get; private set; }
    public decimal RecognizedUnitCost { get; private set; }
    public decimal TotalAmount { get; private set; }
    public decimal AmountPaid { get; private set; }
    public decimal OutstandingAmount { get; private set; }
    public string PaymentMode { get; private set; } = SupplierPaymentMode.Credit;
    public Guid? PaymentAccountId { get; private set; }
    public Guid? SupplierId { get; private set; }
    public string? SupplierName { get; private set; }
    public string? SupplierPhone { get; private set; }
    public string? SupplierAddress { get; private set; }
    public string? SellerName { get; private set; }
    public string? SellerPhone { get; private set; }
    public string? SellerAddress { get; private set; }
    public string? SupplierInvoiceNo { get; private set; }
    public Guid? ImportBatchId { get; private set; }
    public string DocumentClassification { get; private set; } = PurchaseDocumentClassification.Unbilled;
    public Guid? ReclassifiedByUserId { get; private set; }
    public DateTimeOffset? ReclassifiedAt { get; private set; }
    public string? ReclassificationReason { get; private set; }
    public Guid? SupplierPaymentApprovalRequestId { get; private set; }
    public DateOnly PurchaseDate { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public uint RowVersion { get; private set; }

    private Purchase() { }

    public static Purchase Create(Guid tenantId, Guid branchId, Guid productId, decimal qty,
        decimal purchaseRate, Guid? supplierId, string? supplierName, string? supplierPhone,
        string? supplierAddress, DateOnly purchaseDate, Guid createdBy,
        string? supplierInvoiceNo = null, Guid? importBatchId = null,
        string? sellerName = null, string? sellerPhone = null, string? sellerAddress = null,
        DateTimeOffset? createdAt = null, string? deviceId = null, string? operationId = null,
        Guid? productVariantId = null, decimal freight = 0m, decimal purchaseDiscount = 0m,
        decimal nonCreditableTax = 0m, decimal otherAdjustments = 0m,
        decimal amountPaid = 0m, string? paymentMode = null, Guid? paymentAccountId = null,
        string? documentClassification = null, Guid? supplierPaymentApprovalRequestId = null)
    {
        if (supplierPaymentApprovalRequestId == Guid.Empty)
            throw new DomainValidationException("invalid_approval_record", "Supplier payment approval request ID cannot be empty.");

        var normalizedInvoiceNo = string.IsNullOrWhiteSpace(supplierInvoiceNo) ? null : supplierInvoiceNo.Trim();
        if (normalizedInvoiceNo is not null && normalizedInvoiceNo.Contains('\0'))
        {
            throw new DomainValidationException(
                "invalid_supplier_invoice_no",
                "Supplier invoice number cannot contain NUL characters.");
        }

        var resolvedClassification = string.IsNullOrWhiteSpace(documentClassification)
            ? PurchaseDocumentClassification.DefaultForInvoiceNo(normalizedInvoiceNo)
            : PurchaseDocumentClassification.NormalizeOrThrow(documentClassification);

        if (string.Equals(resolvedClassification, PurchaseDocumentClassification.Invoiced, StringComparison.Ordinal)
            && normalizedInvoiceNo is null)
        {
            throw new DomainValidationException(
                "supplier_invoice_no_required",
                "Supplier invoice number is required when classifying a purchase as INVOICED.");
        }

        var landedBreakdown = new LandedCostBreakdown(freight, purchaseDiscount, nonCreditableTax, otherAdjustments);
        var allocation = landedBreakdown.Allocate(qty, purchaseRate);

        var (normalizedTotal, normalizedPaid, normalizedOutstanding, normalizedMode) =
            PurchaseInvoice.ValidateAndResolvePaymentTerms(allocation.TotalLandedCost, amountPaid, paymentMode, paymentAccountId);

        var id = Guid.NewGuid();
        return new Purchase
        {
            Id = id,
            PurchaseInvoiceId = id,
            LineNumber = 1,
            TenantId = tenantId,
            BranchId = branchId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            Qty = qty,
            PurchaseRate = purchaseRate,
            LineDiscount = 0m,
            LineSubtotal = allocation.BaseCost,
            HsnCode = null,
            GstRate = 0m,
            IsTaxCreditable = true,
            Cgst = 0m,
            Sgst = 0m,
            Igst = 0m,
            CreditableTax = 0m,
            LineNonCreditableTax = 0m,
            AllocatedNonCreditableTax = allocation.NonCreditableTax,
            Freight = allocation.Freight,
            PurchaseDiscount = allocation.PurchaseDiscount,
            NonCreditableTax = allocation.NonCreditableTax,
            OtherAdjustments = allocation.OtherAdjustments,
            TotalLandedCost = allocation.TotalLandedCost,
            RecognizedUnitCost = allocation.RecognizedUnitCost,
            TotalAmount = normalizedTotal,
            AmountPaid = normalizedPaid,
            OutstandingAmount = normalizedOutstanding,
            PaymentMode = normalizedMode,
            PaymentAccountId = paymentAccountId,
            SupplierId = supplierId,
            SupplierName = supplierName,
            SupplierPhone = supplierPhone,
            SupplierAddress = supplierAddress,
            SellerName = sellerName,
            SellerPhone = sellerPhone,
            SellerAddress = sellerAddress,
            SupplierInvoiceNo = normalizedInvoiceNo,
            ImportBatchId = importBatchId,
            DocumentClassification = resolvedClassification,
            SupplierPaymentApprovalRequestId = supplierPaymentApprovalRequestId,
            PurchaseDate = purchaseDate,
            CreatedBy = createdBy,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow(),
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId)
        };
    }

    internal static Purchase CreateForInvoice(
        Guid id,
        Guid purchaseInvoiceId,
        int lineNumber,
        Guid tenantId,
        Guid branchId,
        AllocatedPurchaseLine allocated,
        Guid? supplierId,
        string? supplierName,
        string? supplierPhone,
        string? supplierAddress,
        string? sellerName,
        string? sellerPhone,
        string? sellerAddress,
        string? supplierInvoiceNo,
        Guid? importBatchId,
        string documentClassification,
        DateOnly purchaseDate,
        Guid createdBy,
        DateTimeOffset createdAt,
        string? deviceId,
        string? operationId,
        decimal amountPaid,
        string paymentMode,
        Guid? paymentAccountId,
        Guid? supplierPaymentApprovalRequestId)
    {
        var (normalizedTotal, normalizedPaid, normalizedOutstanding, normalizedMode) =
            PurchaseInvoice.ValidateAndResolvePaymentTerms(
                allocated.LineTotalAmount,
                amountPaid,
                paymentMode,
                paymentAccountId);

        return new Purchase
        {
            Id = id,
            PurchaseInvoiceId = purchaseInvoiceId,
            LineNumber = lineNumber,
            TenantId = tenantId,
            BranchId = branchId,
            ProductId = allocated.ProductId,
            ProductVariantId = allocated.ProductVariantId,
            Qty = allocated.Qty,
            PurchaseRate = allocated.PurchaseRate,
            LineDiscount = allocated.LineDiscount,
            LineSubtotal = allocated.LineSubtotal,
            HsnCode = allocated.HsnCode,
            GstRate = allocated.GstRate,
            IsTaxCreditable = allocated.IsTaxCreditable,
            Cgst = allocated.Cgst,
            Sgst = allocated.Sgst,
            Igst = allocated.Igst,
            CreditableTax = allocated.CreditableTax,
            LineNonCreditableTax = allocated.LineNonCreditableTax,
            AllocatedNonCreditableTax = allocated.AllocatedNonCreditableTax,
            Freight = allocated.AllocatedFreight,
            PurchaseDiscount = allocated.AllocatedPurchaseDiscount,
            NonCreditableTax = allocated.TotalNonCreditableTax,
            OtherAdjustments = allocated.AllocatedOtherAdjustments,
            TotalLandedCost = allocated.TotalLandedCost,
            RecognizedUnitCost = allocated.RecognizedUnitCost,
            TotalAmount = normalizedTotal,
            AmountPaid = normalizedPaid,
            OutstandingAmount = normalizedOutstanding,
            PaymentMode = normalizedMode,
            PaymentAccountId = paymentAccountId,
            SupplierId = supplierId,
            SupplierName = supplierName,
            SupplierPhone = supplierPhone,
            SupplierAddress = supplierAddress,
            SellerName = sellerName,
            SellerPhone = sellerPhone,
            SellerAddress = sellerAddress,
            SupplierInvoiceNo = supplierInvoiceNo,
            ImportBatchId = importBatchId,
            DocumentClassification = documentClassification,
            SupplierPaymentApprovalRequestId = supplierPaymentApprovalRequestId,
            PurchaseDate = purchaseDate,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            DeviceId = deviceId,
            OperationId = operationId
        };
    }

    public static Purchase Rehydrate(
        Guid id, Guid tenantId, Guid branchId, Guid productId, decimal qty,
        decimal purchaseRate, Guid? supplierId, string? supplierName, string? supplierPhone,
        string? supplierAddress, string? sellerName, string? sellerPhone, string? sellerAddress,
        string? supplierInvoiceNo, Guid? importBatchId, DateOnly purchaseDate, Guid createdBy, DateTimeOffset createdAt,
        string? deviceId = null, string? operationId = null,
        Guid? productVariantId = null, decimal freight = 0m, decimal purchaseDiscount = 0m,
        decimal nonCreditableTax = 0m, decimal otherAdjustments = 0m,
        decimal? totalLandedCost = null, decimal? recognizedUnitCost = null,
        decimal? totalAmount = null, decimal? amountPaid = null, decimal? outstandingAmount = null,
        string? paymentMode = null, Guid? paymentAccountId = null,
        string? documentClassification = null, Guid? reclassifiedByUserId = null,
        DateTimeOffset? reclassifiedAt = null, string? reclassificationReason = null,
        Guid? supplierPaymentApprovalRequestId = null,
        Guid? purchaseInvoiceId = null,
        int lineNumber = 1,
        decimal lineDiscount = 0m,
        decimal? lineSubtotal = null,
        string? hsnCode = null,
        decimal gstRate = 0m,
        bool isTaxCreditable = true,
        decimal cgst = 0m,
        decimal sgst = 0m,
        decimal igst = 0m,
        decimal creditableTax = 0m,
        decimal lineNonCreditableTax = 0m,
        decimal? allocatedNonCreditableTax = null)
    {
        if (supplierPaymentApprovalRequestId == Guid.Empty)
            throw new DomainValidationException("invalid_approval_record", "Supplier payment approval request ID cannot be empty.");

        var resolvedClassification = string.IsNullOrWhiteSpace(documentClassification)
            ? PurchaseDocumentClassification.DefaultForInvoiceNo(supplierInvoiceNo)
            : PurchaseDocumentClassification.NormalizeOrThrow(documentClassification);

        if (string.Equals(resolvedClassification, PurchaseDocumentClassification.Invoiced, StringComparison.Ordinal)
            && string.IsNullOrWhiteSpace(supplierInvoiceNo))
        {
            throw new DomainValidationException(
                "supplier_invoice_no_required",
                "Supplier invoice number is required when classifying a purchase as INVOICED.");
        }

        var gross = Money.Round2(qty * purchaseRate);
        var roundedLineDiscount = Money.Round2(lineDiscount);
        if (roundedLineDiscount < 0m)
            throw new DomainValidationException("invalid_line_discount", "Line discount cannot be negative.");
        if (roundedLineDiscount > gross)
            throw new DomainValidationException("discount_exceeds_line_total", "Line discount cannot exceed line gross amount.");
        var resolvedLineSubtotal = lineSubtotal.HasValue ? Money.Round2(lineSubtotal.Value) : Money.Round2(gross - roundedLineDiscount);

        var resolvedLandedCost = totalLandedCost.HasValue
            ? Money.Round2(totalLandedCost.Value)
            : Money.Round2(resolvedLineSubtotal + freight - purchaseDiscount + nonCreditableTax + otherAdjustments);
        var resolvedRecognizedUnitCost = recognizedUnitCost ?? Money.Round2(resolvedLandedCost / qty);
        var resolvedTotal = Money.Round2(totalAmount ?? Money.Round2(resolvedLandedCost + creditableTax));
        var resolvedPaid = Money.Round2(amountPaid ?? 0m);
        var (normalizedTotal, normalizedPaid, computedOutstanding, normalizedMode) =
            PurchaseInvoice.ValidateAndResolvePaymentTerms(resolvedTotal, resolvedPaid, paymentMode, paymentAccountId);

        if (outstandingAmount.HasValue && Money.Round2(outstandingAmount.Value) != computedOutstanding)
        {
            throw new DomainValidationException(
                "invalid_outstanding_amount",
                "Outstanding amount must equal total amount minus amount paid.");
        }

        var resolvedAllocatedNonCreditableTax = allocatedNonCreditableTax ?? Money.Round2(nonCreditableTax - lineNonCreditableTax);

        return new Purchase
        {
            Id = id,
            PurchaseInvoiceId = purchaseInvoiceId is { } invId && invId != Guid.Empty ? invId : id,
            LineNumber = lineNumber > 0 ? lineNumber : 1,
            TenantId = tenantId,
            BranchId = branchId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            Qty = qty,
            PurchaseRate = purchaseRate,
            LineDiscount = roundedLineDiscount,
            LineSubtotal = resolvedLineSubtotal,
            HsnCode = string.IsNullOrWhiteSpace(hsnCode) ? null : hsnCode.Trim(),
            GstRate = Money.Round2(gstRate),
            IsTaxCreditable = isTaxCreditable,
            Cgst = Money.Round2(cgst),
            Sgst = Money.Round2(sgst),
            Igst = Money.Round2(igst),
            CreditableTax = Money.Round2(creditableTax),
            LineNonCreditableTax = Money.Round2(lineNonCreditableTax),
            AllocatedNonCreditableTax = Money.Round2(resolvedAllocatedNonCreditableTax),
            Freight = Money.Round2(freight),
            PurchaseDiscount = Money.Round2(purchaseDiscount),
            NonCreditableTax = Money.Round2(nonCreditableTax),
            OtherAdjustments = Money.Round2(otherAdjustments),
            TotalLandedCost = resolvedLandedCost,
            RecognizedUnitCost = resolvedRecognizedUnitCost,
            TotalAmount = normalizedTotal,
            AmountPaid = normalizedPaid,
            OutstandingAmount = computedOutstanding,
            PaymentMode = normalizedMode,
            PaymentAccountId = paymentAccountId,
            SupplierId = supplierId,
            SupplierName = supplierName,
            SupplierPhone = supplierPhone,
            SupplierAddress = supplierAddress,
            SellerName = sellerName,
            SellerPhone = sellerPhone,
            SellerAddress = sellerAddress,
            SupplierInvoiceNo = supplierInvoiceNo,
            ImportBatchId = importBatchId,
            DocumentClassification = resolvedClassification,
            ReclassifiedByUserId = reclassifiedByUserId,
            ReclassifiedAt = reclassifiedAt,
            ReclassificationReason = string.IsNullOrWhiteSpace(reclassificationReason) ? null : reclassificationReason.Trim(),
            SupplierPaymentApprovalRequestId = supplierPaymentApprovalRequestId,
            PurchaseDate = purchaseDate,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId)
        };
    }

    internal void SetSupplierPaymentApproval(Guid approvalRequestId)
    {
        SupplierPaymentApprovalRequestId = approvalRequestId;
    }

    internal void SyncClassificationFromInvoice(
        string supplierInvoiceNo,
        Guid reclassifiedByUserId,
        DateTimeOffset reclassifiedAt,
        string reason)
    {
        SupplierInvoiceNo = supplierInvoiceNo;
        DocumentClassification = PurchaseDocumentClassification.Invoiced;
        ReclassifiedByUserId = reclassifiedByUserId;
        ReclassifiedAt = reclassifiedAt;
        ReclassificationReason = reason;
    }

    /// <summary>
    /// Reclassifies an <c>UNBILLED</c> purchase to <c>INVOICED</c> without altering any financial, quantity, or cost fields.
    /// Downgrading <c>INVOICED</c> to <c>UNBILLED</c> is intentionally disallowed to preserve GST/audit integrity.
    /// </summary>
    public void ReclassifyToInvoiced(
        string supplierInvoiceNo,
        Guid reclassifiedByUserId,
        DateTimeOffset reclassifiedAt,
        string reason)
    {
        if (string.Equals(DocumentClassification, PurchaseDocumentClassification.Invoiced, StringComparison.Ordinal))
        {
            throw new DomainValidationException(
                "purchase_already_invoiced",
                "This purchase is already classified as INVOICED.");
        }

        if (string.IsNullOrWhiteSpace(supplierInvoiceNo))
        {
            throw new DomainValidationException(
                "supplier_invoice_no_required",
                "Supplier invoice number is required when reclassifying an UNBILLED purchase to INVOICED.");
        }

        if (reclassifiedByUserId == Guid.Empty)
            throw new ArgumentException("ReclassifiedByUserId is required.", nameof(reclassifiedByUserId));

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainValidationException(
                "reclassification_reason_required",
                "A reason is required when reclassifying a purchase document.");
        }

        var trimmedInvoiceNo = supplierInvoiceNo.Trim();
        if (trimmedInvoiceNo.Contains('\0'))
        {
            throw new DomainValidationException(
                "invalid_supplier_invoice_no",
                "Supplier invoice number cannot contain NUL characters.");
        }

        var trimmedReason = reason.Trim();
        if (trimmedReason.Contains('\0'))
        {
            throw new DomainValidationException(
                "invalid_reclassification_reason",
                "Reclassification reason cannot contain NUL characters.");
        }

        if (trimmedReason.Length > 500)
        {
            throw new DomainValidationException(
                "invalid_reclassification_reason",
                "Reclassification reason cannot exceed 500 characters.");
        }

        SupplierInvoiceNo = trimmedInvoiceNo;
        DocumentClassification = PurchaseDocumentClassification.Invoiced;
        ReclassifiedByUserId = reclassifiedByUserId;
        ReclassifiedAt = reclassifiedAt;
        ReclassificationReason = trimmedReason;
    }
}
