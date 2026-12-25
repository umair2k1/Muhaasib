using FluentAssertions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Domain.Tests.Common;

public class QuantityRulesAndUomTests
{
    [Theory]
    [InlineData("KG", "kg")]
    [InlineData("l", "L")]
    [InlineData("ML", "ml")]
    [InlineData("pcs", "pcs")]
    [InlineData("BAG", "bag")]
    [InlineData(null, "pcs")]
    [InlineData("", "pcs")]
    public void UnitOfMeasure_Normalize_ReturnsCanonicalCode(string? input, string expected)
    {
        UnitOfMeasure.Normalize(input).Should().Be(expected);
    }

    [Fact]
    public void UnitOfMeasure_Normalize_RejectsUnsupportedUnit()
    {
        var act = () => UnitOfMeasure.Normalize("ton");
        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_unit_of_measure");
    }

    [Fact]
    public void ConvertToBase_BuiltInMetricPairs_ConvertAccurately()
    {
        var kgUom = new EffectiveUom(UnitOfMeasure.Kg, AllowDecimalQty: true);
        var grams = QuantityRules.ConvertToBase(250m, "g", kgUom);
        grams.BaseQty.Should().Be(0.25m);
        grams.EnteredQty.Should().Be(250m);
        grams.EnteredUnit.Should().Be("g");
        grams.BaseUnit.Should().Be("kg");

        var lUom = new EffectiveUom(UnitOfMeasure.L, AllowDecimalQty: true);
        QuantityRules.ConvertToBase(500m, "ml", lUom).BaseQty.Should().Be(0.5m);

        var mUom = new EffectiveUom(UnitOfMeasure.M, AllowDecimalQty: true);
        QuantityRules.ConvertToBase(175m, "cm", mUom).BaseQty.Should().Be(1.75m);

        var gUom = new EffectiveUom(UnitOfMeasure.G, AllowDecimalQty: true);
        QuantityRules.ConvertToBase(1.5m, "kg", gUom).BaseQty.Should().Be(1500m);
    }

    [Fact]
    public void ConvertToBase_SecondaryUnit_ConvertsAccurately()
    {
        var sugarUom = new EffectiveUom(UnitOfMeasure.Kg, AllowDecimalQty: true, UnitOfMeasure.Bag, 25m);
        var res = QuantityRules.ConvertToBase(1.5m, "bag", sugarUom);
        res.BaseQty.Should().Be(37.5m);

        // Count item with secondary box of 12 allows whole-number box or half-box resolving to integer pcs
        var soapUom = new EffectiveUom(UnitOfMeasure.Pcs, AllowDecimalQty: false, UnitOfMeasure.Box, 12m);
        QuantityRules.ConvertToBase(0.5m, "box", soapUom).BaseQty.Should().Be(6m);
        var act = () => QuantityRules.ConvertToBase(0.1m, "box", soapUom);
        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("integer_quantity_required");
    }

    [Fact]
    public void ConvertToBase_RejectsPrecisionExceedingThreeDecimals_NeverTruncates()
    {
        var kgUom = new EffectiveUom(UnitOfMeasure.Kg, AllowDecimalQty: true);
        var direct = () => QuantityRules.ConvertToBase(1.2345m, "kg", kgUom);
        direct.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_quantity_precision");

        // 0.5 g = 0.0005 kg -> exceeds 3 decimal places in base unit kg
        var viaMetric = () => QuantityRules.ConvertToBase(0.5m, "g", kgUom);
        viaMetric.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_quantity_precision");
    }

    [Fact]
    public void ConvertToBase_RejectsInconsistentSecondaryMetricFactor()
    {
        var act = () => QuantityRules.ValidateSecondaryUnit("kg", "g", 0.01m);
        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_unit_conversion_factor");
    }

    [Fact]
    public void Product_And_Variant_SerializedEnforcesIntegerOnly()
    {
        var tenantId = Guid.NewGuid();
        var serializedAct = () => Product.Create(
            tenantId, "AC", "Appliances", 30000m, 25000m, 18m, "8415",
            isSerialized: true, allowDecimalQty: true);
        serializedAct.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("serialized_product_decimal_not_allowed");

        var product = Product.Create(
            tenantId, "AC", "Appliances", 30000m, 25000m, 18m, "8415",
            isSerialized: true, allowDecimalQty: false);
        var variant = ProductVariant.Create(tenantId, product.Id, "AC-1", "1.5 Ton", 30000m, 25000m);

        var overrideAct = () => variant.ConfigureUnitOfMeasureOverride("kg", true, null, null, product);
        overrideAct.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("serialized_product_decimal_not_allowed");
    }

    [Fact]
    public void Product_ResolveEffectiveUom_InheritsAndOverridesSafely()
    {
        var tenantId = Guid.NewGuid();
        var product = Product.Create(
            tenantId, "Basmati Rice", "Grocery", 120m, 90m, 5m, "1006",
            unitOfMeasure: "kg", allowDecimalQty: true,
            secondaryUnitOfMeasure: "bag", secondaryToBaseFactor: 25m);

        // Inherited variant
        var looseVariant = ProductVariant.Create(tenantId, product.Id, "RICE-LOOSE", "Loose", 120m, 90m);
        var looseUom = product.ResolveEffectiveUom(looseVariant);
        looseUom.BaseUnit.Should().Be("kg");
        looseUom.AllowDecimalQty.Should().BeTrue();
        looseUom.SecondaryUnit.Should().Be("bag");
        looseUom.SecondaryToBaseFactor.Should().Be(25m);

        // Overridden sealed-pack variant (changes base unit to pack -> must not inherit kg's bag=25 factor)
        var packVariant = ProductVariant.Create(tenantId, product.Id, "RICE-PACK", "5kg Pack", 580m, 450m);
        packVariant.ConfigureUnitOfMeasureOverride("pack", false, null, null, product);
        var packUom = product.ResolveEffectiveUom(packVariant);
        packUom.BaseUnit.Should().Be("pack");
        packUom.AllowDecimalQty.Should().BeFalse();
        packUom.SecondaryUnit.Should().BeNull();
        packUom.SecondaryToBaseFactor.Should().BeNull();
    }

    [Fact]
    public void Fractional_LandedCost_And_PooledWac_CalculateAccurately()
    {
        var breakdown = new LandedCostBreakdown(Freight: 150m, PurchaseDiscount: 50m);
        var alloc = breakdown.Allocate(qty: 12.5m, purchaseRate: 80m);
        // Base = 1000, landed = 1000 + 150 - 50 = 1100, unit = 1100 / 12.5 = 88.00
        alloc.BaseCost.Should().Be(1000m);
        alloc.TotalLandedCost.Should().Be(1100m);
        alloc.RecognizedUnitCost.Should().Be(88m);

        var pool = InventoryCostPool.Create(Guid.NewGuid(), Guid.NewGuid(), null, initialAverageUnitCost: 80m, initialTotalQty: 7.5m);
        var recalc = pool.ApplyPurchase(12.5m, alloc.TotalLandedCost);
        // (7.5 * 80 + 1100) / 20 = 1700 / 20 = 85.00
        recalc.NewTotalQty.Should().Be(20m);
        recalc.NewAvgCost.Should().Be(85m);
        pool.TotalQty.Should().Be(20m);
        pool.AverageUnitCost.Should().Be(85m);
    }

    [Fact]
    public void Fractional_Transfer_And_SupplierReturn_PreserveExactQuantities()
    {
        var transfer = InventoryTransfer.CreatePending(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            qty: 5.5m, imeiIds: null, createdBy: Guid.NewGuid(), unitCost: 100m);
        transfer.RecordReceipt(receivedQty: 3.25m, damagedQty: 0.75m, shortQty: 0m, receivedBy: Guid.NewGuid());
        transfer.Status.Should().Be(TransferStatus.PartiallyReceived);
        transfer.RemainingInTransitQty.Should().Be(1.5m);

        var shorted = transfer.CloseWithDiscrepancy(Guid.NewGuid(), "Leakage in transit");
        shorted.Should().Be(1.5m);
        transfer.Status.Should().Be(TransferStatus.ClosedWithDiscrepancy);
        transfer.RemainingInTransitQty.Should().Be(0m);

        var ret = SupplierReturn.Create(
            Guid.NewGuid(), Guid.NewGuid(), "RET-1", new DateOnly(2026, 12, 25),
            Guid.NewGuid(), null, null, SettlementType.PayableDeduction, "Quality", null, Guid.NewGuid());
        ret.AddItem(Guid.NewGuid(), "Almonds", qty: 1.375m, purchasePrice: 800m, returnRate: 800m);
        ret.TotalQty.Should().Be(1.375m);
        ret.TotalAmount.Should().Be(1100m);
    }
}
