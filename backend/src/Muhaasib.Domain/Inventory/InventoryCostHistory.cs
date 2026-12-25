namespace Muhaasib.Domain.Inventory;

public class InventoryCostHistory
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid? ProductVariantId { get; private set; }
    public Guid? PurchaseId { get; private set; }
    public decimal PreviousAvgCost { get; private set; }
    public decimal NewAvgCost { get; private set; }
    public decimal PreviousTotalQty { get; private set; }
    public decimal AddedQty { get; private set; }
    public decimal NewTotalQty { get; private set; }
    public decimal BasePurchaseRate { get; private set; }
    public decimal Freight { get; private set; }
    public decimal PurchaseDiscount { get; private set; }
    public decimal NonCreditableTax { get; private set; }
    public decimal OtherAdjustments { get; private set; }
    public decimal TotalLandedCost { get; private set; }
    public decimal RecognizedUnitCost { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid CreatedBy { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }

    private InventoryCostHistory() { }

    public static InventoryCostHistory Create(
        Guid tenantId,
        Guid branchId,
        Guid productId,
        Guid? productVariantId,
        Guid? purchaseId,
        PooledWacRecalculation recalculation,
        decimal basePurchaseRate,
        LandedCostAllocation allocation,
        Guid createdBy,
        DateTimeOffset? createdAt = null,
        string? deviceId = null,
        string? operationId = null)
    {
        return new InventoryCostHistory
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = branchId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            PurchaseId = purchaseId,
            PreviousAvgCost = recalculation.PreviousAvgCost,
            NewAvgCost = recalculation.NewAvgCost,
            PreviousTotalQty = recalculation.PreviousTotalQty,
            AddedQty = recalculation.AddedQty,
            NewTotalQty = recalculation.NewTotalQty,
            BasePurchaseRate = basePurchaseRate,
            Freight = allocation.Freight,
            PurchaseDiscount = allocation.PurchaseDiscount,
            NonCreditableTax = allocation.NonCreditableTax,
            OtherAdjustments = allocation.OtherAdjustments,
            TotalLandedCost = allocation.TotalLandedCost,
            RecognizedUnitCost = allocation.RecognizedUnitCost,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow(),
            CreatedBy = createdBy,
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId)
        };
    }

    public static InventoryCostHistory Rehydrate(
        Guid id,
        Guid tenantId,
        Guid branchId,
        Guid productId,
        Guid? productVariantId,
        Guid? purchaseId,
        decimal previousAvgCost,
        decimal newAvgCost,
        decimal previousTotalQty,
        decimal addedQty,
        decimal newTotalQty,
        decimal basePurchaseRate,
        decimal freight,
        decimal purchaseDiscount,
        decimal nonCreditableTax,
        decimal otherAdjustments,
        decimal totalLandedCost,
        decimal recognizedUnitCost,
        DateTimeOffset createdAt,
        Guid createdBy,
        string? deviceId,
        string? operationId)
    {
        return new InventoryCostHistory
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            PurchaseId = purchaseId,
            PreviousAvgCost = previousAvgCost,
            NewAvgCost = newAvgCost,
            PreviousTotalQty = previousTotalQty,
            AddedQty = addedQty,
            NewTotalQty = newTotalQty,
            BasePurchaseRate = basePurchaseRate,
            Freight = freight,
            PurchaseDiscount = purchaseDiscount,
            NonCreditableTax = nonCreditableTax,
            OtherAdjustments = otherAdjustments,
            TotalLandedCost = totalLandedCost,
            RecognizedUnitCost = recognizedUnitCost,
            CreatedAt = createdAt,
            CreatedBy = createdBy,
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId)
        };
    }
}
