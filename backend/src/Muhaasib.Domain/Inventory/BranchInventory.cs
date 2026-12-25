using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Inventory;

public class BranchInventory
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid? ProductVariantId { get; private set; }
    public decimal StockQty { get; private set; }
    public decimal InTransitQty { get; private set; }
    public decimal DamagedQty { get; private set; }
    public decimal CostPrice { get; private set; }
    public decimal? SellPriceOverride { get; private set; }
    public decimal LowStockThreshold { get; private set; } = 3m;

    private BranchInventory() { }

    public static BranchInventory Create(Guid tenantId, Guid branchId, Guid productId, Guid? productVariantId = null)
        => new() { Id = Guid.NewGuid(), TenantId = tenantId, BranchId = branchId, ProductId = productId, ProductVariantId = productVariantId };

    public static BranchInventory Rehydrate(
        Guid id, Guid tenantId, Guid branchId, Guid productId,
        decimal stockQty, decimal costPrice, decimal? sellPriceOverride, decimal lowStockThreshold,
        Guid? productVariantId = null, decimal inTransitQty = 0m, decimal damagedQty = 0m)
    {
        return new BranchInventory
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            StockQty = stockQty,
            InTransitQty = inTransitQty,
            DamagedQty = damagedQty,
            CostPrice = costPrice,
            SellPriceOverride = sellPriceOverride,
            LowStockThreshold = lowStockThreshold
        };
    }

    public void IncreaseStock(decimal qty, decimal? newCostPrice = null)
    {
        QuantityRules.EnsurePositive(qty);
        StockQty = QuantityRules.NormalizeScale(StockQty + qty);
        if (newCostPrice is not null && newCostPrice.Value > 0) CostPrice = newCostPrice.Value;
    }

    public void DecreaseStock(decimal qty)
    {
        QuantityRules.EnsurePositive(qty);
        if (StockQty < qty) throw new DomainValidationException("insufficient_stock", "Not enough stock available.");
        StockQty = QuantityRules.NormalizeScale(StockQty - qty);
    }

    public void MoveToInTransit(decimal qty)
    {
        QuantityRules.EnsurePositive(qty);
        if (StockQty < qty) throw new DomainValidationException("insufficient_stock", "Not enough stock available.");
        StockQty = QuantityRules.NormalizeScale(StockQty - qty);
        InTransitQty = QuantityRules.NormalizeScale(InTransitQty + qty);
    }

    public void ReleaseInTransit(decimal qty)
    {
        QuantityRules.EnsurePositive(qty);
        if (InTransitQty < qty)
            throw new DomainValidationException("insufficient_in_transit_stock", "Not enough in-transit stock to release.");
        InTransitQty = QuantityRules.NormalizeScale(InTransitQty - qty);
    }

    public void IncreaseDamagedStock(decimal qty, decimal? newCostPrice = null)
    {
        QuantityRules.EnsurePositive(qty);
        DamagedQty = QuantityRules.NormalizeScale(DamagedQty + qty);
        if (newCostPrice is not null && newCostPrice.Value > 0) CostPrice = newCostPrice.Value;
    }

    public void DecreaseDamagedStock(decimal qty)
    {
        QuantityRules.EnsurePositive(qty);
        if (DamagedQty < qty) throw new DomainValidationException("insufficient_damaged_stock", "Not enough damaged stock available.");
        DamagedQty = QuantityRules.NormalizeScale(DamagedQty - qty);
    }

    public void MoveToDamaged(decimal qty)
    {
        QuantityRules.EnsurePositive(qty);
        if (StockQty < qty) throw new DomainValidationException("insufficient_stock", "Not enough stock available.");
        StockQty = QuantityRules.NormalizeScale(StockQty - qty);
        DamagedQty = QuantityRules.NormalizeScale(DamagedQty + qty);
    }

    public void RestoreDamagedToSellable(decimal qty)
    {
        QuantityRules.EnsurePositive(qty);
        if (DamagedQty < qty) throw new DomainValidationException("insufficient_damaged_stock", "Not enough damaged stock available.");
        DamagedQty = QuantityRules.NormalizeScale(DamagedQty - qty);
        StockQty = QuantityRules.NormalizeScale(StockQty + qty);
    }

    public void SetSellPriceOverride(decimal? price)
    {
        if (price is not null && price < 0) throw new DomainValidationException("invalid_sell_price", "Sell price cannot be negative.");
        SellPriceOverride = price;
    }

    public void SetLowStockThreshold(decimal threshold)
    {
        QuantityRules.EnsureNonNegative(threshold, "Threshold", "invalid_threshold");
        LowStockThreshold = QuantityRules.NormalizeScale(threshold);
    }

    public decimal ResolveSellPrice(decimal productSellPrice) => SellPriceOverride ?? productSellPrice;
}
