using FluentAssertions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Purchasing;

namespace Muhaasib.Domain.Tests.Inventory;

public class PooledWacAndLandedCostTests
{
    [Fact]
    public void RecalculatePooledWac_SpecReferenceExample_Produces550PerUnit()
    {
        // Existing inventory: 10 units @ ₹500 = ₹5,000
        // New purchase: 10 units @ ₹600 = ₹6,000
        // Combined: 20 units @ ₹550
        var result = ValuationCalculator.RecalculatePooledWac(
            existingQty: 10,
            existingAvgCost: 500m,
            addedQty: 10,
            addedTotalCost: 6000m);

        result.PreviousAvgCost.Should().Be(500.00m);
        result.PreviousTotalQty.Should().Be(10);
        result.AddedQty.Should().Be(10);
        result.NewTotalQty.Should().Be(20);
        result.ExistingValue.Should().Be(5000.00m);
        result.AddedTotalCost.Should().Be(6000.00m);
        result.NewTotalValue.Should().Be(11000.00m);
        result.NewAvgCost.Should().Be(550.00m);
        result.RecognizedUnitCost.Should().Be(600.00m);
    }

    [Fact]
    public void LandedCostAllocation_WithComponents_ProducesExpectedRecognizedUnitCostAndWac()
    {
        // 10 units @ ₹580 = ₹5,800 base + ₹250 freight - ₹100 discount + ₹30 non-creditable tax + ₹20 other = ₹6,000 total => ₹600/unit
        var breakdown = new LandedCostBreakdown(
            Freight: 250m,
            PurchaseDiscount: 100m,
            NonCreditableTax: 30m,
            OtherAdjustments: 20m);

        var allocation = breakdown.Allocate(qty: 10, purchaseRate: 580m);

        allocation.BaseCost.Should().Be(5800.00m);
        allocation.TotalLandedCost.Should().Be(6000.00m);
        allocation.RecognizedUnitCost.Should().Be(600.00m);

        var wac = ValuationCalculator.RecalculatePooledWac(10, 500m, 10, allocation.TotalLandedCost);
        wac.NewAvgCost.Should().Be(550.00m);
    }

    [Fact]
    public void LandedCostAllocation_NegativeComponentsOrNegativeNetTotal_ThrowsDomainValidationException()
    {
        var negFreight = new LandedCostBreakdown(Freight: -10m);
        var actFreight = () => negFreight.Allocate(5, 100m);
        actFreight.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_freight");

        var negDiscount = new LandedCostBreakdown(PurchaseDiscount: -5m);
        var actDiscount = () => negDiscount.Allocate(5, 100m);
        actDiscount.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_purchase_discount");

        var negTax = new LandedCostBreakdown(NonCreditableTax: -1m);
        var actTax = () => negTax.Allocate(5, 100m);
        actTax.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_non_creditable_tax");

        var excessiveDiscount = new LandedCostBreakdown(PurchaseDiscount: 600m);
        var actNet = () => excessiveDiscount.Allocate(5, 100m);
        actNet.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_landed_cost");
    }

    [Fact]
    public void InventoryCostPool_SalesConsumeCurrentAverage_SubsequentPurchaseRecalculatesFromRemainingQty()
    {
        var tenantId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var pool = InventoryCostPool.Create(tenantId, productId, variantId, 0m, 0);

        // Purchase 1: 10 @ 500 -> avg 500
        var p1 = pool.ApplyPurchase(10, 5000m);
        p1.NewAvgCost.Should().Be(500.00m);
        pool.TotalQty.Should().Be(10);

        // Sale of 2 units does not alter AverageUnitCost
        pool.AdjustQty(-2);
        pool.TotalQty.Should().Be(8);
        pool.AverageUnitCost.Should().Be(500.00m);

        // Purchase 2: 10 @ 600 -> (8*500 + 6000) / 18 = 10000 / 18 = 555.56
        var p2 = pool.ApplyPurchase(10, 6000m);
        p2.NewAvgCost.Should().Be(555.56m);
        pool.TotalQty.Should().Be(18);
        pool.AverageUnitCost.Should().Be(555.56m);
    }

    [Fact]
    public void PurchaseAndTransfer_PreserveLandedCostAndTransferUnitCost()
    {
        var tenantId = Guid.NewGuid();
        var branchA = Guid.NewGuid();
        var branchB = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var variantId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var purchase = Purchase.Create(
            tenantId, branchA, productId, 10, 580m,
            null, "Test Supplier", null, null,
            new DateOnly(2026, 12, 18), userId,
            productVariantId: variantId,
            freight: 250m, purchaseDiscount: 50m);

        purchase.TotalLandedCost.Should().Be(6000.00m);
        purchase.RecognizedUnitCost.Should().Be(600.00m);

        var transfer = InventoryTransfer.CreatePending(
            tenantId, branchA, branchB, productId, 4, null, userId,
            productVariantId: variantId, unitCost: 550.00m);

        transfer.ProductVariantId.Should().Be(variantId);
        transfer.UnitCost.Should().Be(550.00m);
    }
}
