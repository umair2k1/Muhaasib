using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory;

public record StockDeductionResult(
    int DeductedQty,
    int AvailableQtyBefore,
    int ShortageQty,
    decimal UnitCost);

public interface IInventoryStockService
{
    Task ReserveAndDecrementStockAsync(Guid branchId, Guid productId, int qty, string movementType,
        string refType, string refId, CancellationToken ct, Guid? productVariantId = null,
        bool allowProductLevelFallback = false);

    Task<StockDeductionResult> DeductStockOrClampAsync(Guid branchId, Guid productId, int qty, string movementType,
        string refType, string refId, CancellationToken ct, Guid? productVariantId = null,
        bool allowProductLevelFallback = false);

    Task IncreaseStockAsync(Guid branchId, Guid productId, int qty, decimal? newCostPrice,
        string movementType, string refType, string refId, CancellationToken ct, Guid? productVariantId = null,
        bool applyCostOnlyIfNewRow = false);

    Task DispatchTransferStockAsync(Guid branchId, Guid productId, int qty,
        string refType, string refId, CancellationToken ct, Guid? productVariantId = null);

    Task ReleaseInTransitStockAsync(Guid branchId, Guid productId, int qty,
        CancellationToken ct, Guid? productVariantId = null);

    Task IncreaseDamagedStockAsync(Guid branchId, Guid productId, int qty, decimal? unitCost,
        string refType, string refId, CancellationToken ct, Guid? productVariantId = null,
        string movementType = MovementType.TransferDamaged);

    Task MoveStockToDamagedAsync(Guid branchId, Guid productId, int qty,
        string refType, string refId, CancellationToken ct, Guid? productVariantId = null,
        IReadOnlyList<string>? serialNumbers = null);

    Task AdjustDamagedStockAsync(Guid branchId, Guid productId, int qtyDelta,
        string refType, string refId, CancellationToken ct, Guid? productVariantId = null);

    Task AdjustCostPoolQuantityOnlyAsync(Guid productId, Guid? productVariantId, int qtyDelta, CancellationToken ct);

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
