using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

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
        decimal nonCreditableTax = 0m, decimal otherAdjustments = 0m)
    {
        var landedBreakdown = new LandedCostBreakdown(freight, purchaseDiscount, nonCreditableTax, otherAdjustments);
        var allocation = landedBreakdown.Allocate(qty, purchaseRate);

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
        decimal? totalLandedCost = null, decimal? recognizedUnitCost = null)
    {
        var allocation = new LandedCostBreakdown(freight, purchaseDiscount, nonCreditableTax, otherAdjustments)
            .Allocate(qty, purchaseRate);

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
            TotalLandedCost = totalLandedCost ?? allocation.TotalLandedCost,
            RecognizedUnitCost = recognizedUnitCost ?? allocation.RecognizedUnitCost,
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
}
