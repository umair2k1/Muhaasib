using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Domain.Tests.Inventory;

public class BranchInventoryTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid BranchId = Guid.NewGuid();
    private static readonly Guid ProductId = Guid.NewGuid();

    [Fact]
    public void IncreaseStock_IncrementsStock_AndUpdatesCostPriceWhenPositive()
    {
        var inventory = BranchInventory.Create(TenantId, BranchId, ProductId);

        inventory.IncreaseStock(10, 500m);

        Assert.Equal(10, inventory.StockQty);
        Assert.Equal(500m, inventory.CostPrice);

        inventory.IncreaseStock(5, null);
        Assert.Equal(15, inventory.StockQty);
        Assert.Equal(500m, inventory.CostPrice);
    }

    [Fact]
    public void DecreaseStock_BeyondAvailable_ThrowsInsufficientStock()
    {
        var inventory = BranchInventory.Create(TenantId, BranchId, ProductId);
        inventory.IncreaseStock(5);

        var ex = Assert.Throws<DomainValidationException>(() => inventory.DecreaseStock(10));
        Assert.Equal("insufficient_stock", ex.Code);
    }

    [Fact]
    public void ResolveSellPrice_ReturnsOverrideWhenSet_ElseProductPrice()
    {
        var inventory = BranchInventory.Create(TenantId, BranchId, ProductId);

        Assert.Equal(1000m, inventory.ResolveSellPrice(1000m));

        inventory.SetSellPriceOverride(950m);
        Assert.Equal(950m, inventory.ResolveSellPrice(1000m));

        inventory.SetSellPriceOverride(null);
        Assert.Equal(1000m, inventory.ResolveSellPrice(1000m));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-100)]
    public void SetLowStockThreshold_Negative_ThrowsInvalidThreshold(int threshold)
    {
        var inventory = BranchInventory.Create(TenantId, BranchId, ProductId);

        var ex = Assert.Throws<DomainValidationException>(() => inventory.SetLowStockThreshold(threshold));
        Assert.Equal("invalid_threshold", ex.Code);
    }

    [Fact]
    public void SetSellPriceOverride_Negative_ThrowsInvalidSellPrice()
    {
        var inventory = BranchInventory.Create(TenantId, BranchId, ProductId);

        var ex = Assert.Throws<DomainValidationException>(() => inventory.SetSellPriceOverride(-10m));
        Assert.Equal("invalid_sell_price", ex.Code);
    }

    [Fact]
    public void MoveToInTransit_And_ReleaseInTransit_EnforceNonNegativeInvariants()
    {
        var inventory = BranchInventory.Create(TenantId, BranchId, ProductId);
        inventory.IncreaseStock(10, 500m);

        inventory.MoveToInTransit(4);
        Assert.Equal(6, inventory.StockQty);
        Assert.Equal(4, inventory.InTransitQty);

        var overMove = Assert.Throws<DomainValidationException>(() => inventory.MoveToInTransit(7));
        Assert.Equal("insufficient_stock", overMove.Code);

        inventory.ReleaseInTransit(3);
        Assert.Equal(1, inventory.InTransitQty);

        var overRelease = Assert.Throws<DomainValidationException>(() => inventory.ReleaseInTransit(2));
        Assert.Equal("insufficient_in_transit_stock", overRelease.Code);
    }

    [Fact]
    public void IncreaseDamagedStock_IncrementsDamagedQtyWithoutTouchingAvailableStock()
    {
        var inventory = BranchInventory.Create(TenantId, BranchId, ProductId);
        inventory.IncreaseDamagedStock(3, 450m);

        Assert.Equal(0, inventory.StockQty);
        Assert.Equal(3, inventory.DamagedQty);
        Assert.Equal(450m, inventory.CostPrice);
    }

    [Fact]
    public void MoveToDamaged_DecreaseDamaged_And_RestoreDamaged_EnforceInvariants()
    {
        var inventory = BranchInventory.Create(TenantId, BranchId, ProductId);
        inventory.IncreaseStock(10, 500m);

        inventory.MoveToDamaged(4);
        Assert.Equal(6, inventory.StockQty);
        Assert.Equal(4, inventory.DamagedQty);

        var overMove = Assert.Throws<DomainValidationException>(() => inventory.MoveToDamaged(7));
        Assert.Equal("insufficient_stock", overMove.Code);

        inventory.RestoreDamagedToSellable(1);
        Assert.Equal(7, inventory.StockQty);
        Assert.Equal(3, inventory.DamagedQty);

        inventory.DecreaseDamagedStock(2);
        Assert.Equal(1, inventory.DamagedQty);

        var overDecrease = Assert.Throws<DomainValidationException>(() => inventory.DecreaseDamagedStock(2));
        Assert.Equal("insufficient_damaged_stock", overDecrease.Code);
    }
}
