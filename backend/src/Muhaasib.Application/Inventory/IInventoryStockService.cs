using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory;

public interface IInventoryStockService
{
    Task ReserveAndDecrementStockAsync(Guid branchId, Guid productId, int qty, string movementType,
        string refType, string refId, CancellationToken ct, Guid? productVariantId = null,
        bool allowProductLevelFallback = false);

    Task IncreaseStockAsync(Guid branchId, Guid productId, int qty, decimal? newCostPrice,
        string movementType, string refType, string refId, CancellationToken ct, Guid? productVariantId = null);

    Task<PooledWacRecalculation> RecordPurchaseStockAsync(
        Guid branchId,
        Guid productId,
        Guid? productVariantId,
        Guid purchaseId,
        int qty,
        decimal basePurchaseRate,
        LandedCostAllocation allocation,
        DateTimeOffset now,
        Guid userId,
        string? deviceId,
        string? operationId,
        CancellationToken ct);

    Task<decimal> GetPooledAverageCostAsync(Guid productId, Guid? productVariantId, CancellationToken ct, Guid? branchId = null);

    Task SellImeiAsync(Guid imeiRowId, Guid saleId, Guid saleItemId, CancellationToken ct);
    Task RestoreImeiToStockAsync(Guid imeiRowId, CancellationToken ct);
    Task<InventoryImeiSnapshot> LoadImeiForSaleAsync(Guid branchId, string imei, CancellationToken ct);
}
