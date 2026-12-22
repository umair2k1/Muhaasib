using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Domain.Purchasing;

public class Purchase
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid? ProductVariantId { get; private set; }
    public int Qty { get; private set; }
    public decimal PurchaseRate { get; private set; }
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
    public DateOnly PurchaseDate { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }

    private Purchase() { }

    public static Purchase Create(Guid tenantId, Guid branchId, Guid productId, int qty,
        decimal purchaseRate, Guid? supplierId, string? supplierName, string? supplierPhone,
        string? supplierAddress, DateOnly purchaseDate, Guid createdBy,
        string? supplierInvoiceNo = null, Guid? importBatchId = null,
        string? sellerName = null, string? sellerPhone = null, string? sellerAddress = null,
        DateTimeOffset? createdAt = null, string? deviceId = null, string? operationId = null,
        Guid? productVariantId = null, decimal freight = 0m, decimal purchaseDiscount = 0m,
        decimal nonCreditableTax = 0m, decimal otherAdjustments = 0m,
        decimal amountPaid = 0m, string? paymentMode = null, Guid? paymentAccountId = null)
    {
        var landedBreakdown = new LandedCostBreakdown(freight, purchaseDiscount, nonCreditableTax, otherAdjustments);
        var allocation = landedBreakdown.Allocate(qty, purchaseRate);

        var (normalizedTotal, normalizedPaid, normalizedOutstanding, normalizedMode) =
            ValidateAndResolvePaymentTerms(allocation.TotalLandedCost, amountPaid, paymentMode, paymentAccountId);

        return new Purchase
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = branchId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            Qty = qty,
            PurchaseRate = purchaseRate,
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
            SupplierInvoiceNo = supplierInvoiceNo,
            ImportBatchId = importBatchId,
            PurchaseDate = purchaseDate,
            CreatedBy = createdBy,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow(),
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId)
        };
    }

    public static Purchase Rehydrate(
        Guid id, Guid tenantId, Guid branchId, Guid productId, int qty,
        decimal purchaseRate, Guid? supplierId, string? supplierName, string? supplierPhone,
        string? supplierAddress, string? sellerName, string? sellerPhone, string? sellerAddress,
        string? supplierInvoiceNo, Guid? importBatchId, DateOnly purchaseDate, Guid createdBy, DateTimeOffset createdAt,
        string? deviceId = null, string? operationId = null,
        Guid? productVariantId = null, decimal freight = 0m, decimal purchaseDiscount = 0m,
        decimal nonCreditableTax = 0m, decimal otherAdjustments = 0m,
        decimal? totalLandedCost = null, decimal? recognizedUnitCost = null,
        decimal? totalAmount = null, decimal? amountPaid = null, decimal? outstandingAmount = null,
        string? paymentMode = null, Guid? paymentAccountId = null)
    {
        var allocation = new LandedCostBreakdown(freight, purchaseDiscount, nonCreditableTax, otherAdjustments)
            .Allocate(qty, purchaseRate);

        var resolvedLandedCost = totalLandedCost ?? allocation.TotalLandedCost;
        var resolvedTotal = Money.Round2(totalAmount ?? resolvedLandedCost);
        var resolvedPaid = Money.Round2(amountPaid ?? 0m);
        var (normalizedTotal, normalizedPaid, computedOutstanding, normalizedMode) =
            ValidateAndResolvePaymentTerms(resolvedTotal, resolvedPaid, paymentMode, paymentAccountId);

        if (outstandingAmount.HasValue && Money.Round2(outstandingAmount.Value) != computedOutstanding)
        {
            throw new DomainValidationException(
                "invalid_outstanding_amount",
                "Outstanding amount must equal total amount minus amount paid.");
        }

        return new Purchase
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            Qty = qty,
            PurchaseRate = purchaseRate,
            Freight = allocation.Freight,
            PurchaseDiscount = allocation.PurchaseDiscount,
            NonCreditableTax = allocation.NonCreditableTax,
            OtherAdjustments = allocation.OtherAdjustments,
            TotalLandedCost = resolvedLandedCost,
            RecognizedUnitCost = recognizedUnitCost ?? allocation.RecognizedUnitCost,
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
            PurchaseDate = purchaseDate,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId)
        };
    }

    private static (decimal TotalAmount, decimal AmountPaid, decimal OutstandingAmount, string PaymentMode)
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
