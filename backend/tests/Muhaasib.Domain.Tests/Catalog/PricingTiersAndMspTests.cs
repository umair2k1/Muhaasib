using FluentAssertions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Domain.Tests.Catalog;

public class PricingTiersAndMspTests
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly DateTimeOffset _now = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ProductVariant_Supports_Wholesale_And_Optional_Msp_And_Rejects_Negative()
    {
        var product = Product.Create(
            _tenantId, "Prestige Cooker 5L", "Pressure Cooker",
            sellPrice: 2500m, purchasePrice: 1600m, gstRate: 18m, hsnCode: "7615",
            createdAt: _now, wholesalePrice: 2100m, minimumSellingPrice: 2200m);

        product.WholesalePrice.Should().Be(2100m);
        product.MinimumSellingPrice.Should().Be(2200m);

        var variant = ProductVariant.Create(
            _tenantId, product.Id, "PRE-5L", "5 Litre",
            sellPrice: 2500m, purchasePrice: 1600m,
            isDefault: true, createdAt: _now,
            wholesalePrice: 2100m, minimumSellingPrice: 2200m);

        variant.WholesalePrice.Should().Be(2100m);
        variant.MinimumSellingPrice.Should().Be(2200m);

        variant.UpdatePricingTiers(2600m, 2150m, null, 1650m);
        variant.SellPrice.Should().Be(2600m);
        variant.WholesalePrice.Should().Be(2150m);
        variant.MinimumSellingPrice.Should().BeNull();

        var negWholesale = () => variant.UpdatePricingTiers(2600m, -1m, 2000m, 1650m);
        negWholesale.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_wholesale_price");

        var negMsp = () => variant.UpdatePricingTiers(2600m, 2150m, -10m, 1650m);
        negMsp.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_minimum_selling_price");
    }

    [Fact]
    public void PriceTier_Normalize_Handles_Retail_Wholesale_And_Invalid()
    {
        PriceTier.Normalize(null).Should().Be(PriceTier.Retail);
        PriceTier.Normalize("retail").Should().Be(PriceTier.Retail);
        PriceTier.Normalize("WHOLESALE").Should().Be(PriceTier.Wholesale);

        var invalid = () => PriceTier.Normalize("Vip");
        invalid.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_price_tier");
    }

    [Fact]
    public void User_SetDiscountLimits_Validates_Ranges()
    {
        var user = User.Create(_tenantId, "worker@shop.test", "hash", "Worker", _now);
        user.SetDiscountLimits(10m, 500m);
        user.MaxDiscountPercent.Should().Be(10m);
        user.MaxDiscountAmount.Should().Be(500m);

        user.SetDiscountLimits(null, null);
        user.MaxDiscountPercent.Should().BeNull();
        user.MaxDiscountAmount.Should().BeNull();

        var badPercent = () => user.SetDiscountLimits(101m, null);
        badPercent.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_discount_limit");

        var badAmount = () => user.SetDiscountLimits(null, -1m);
        badAmount.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_discount_limit");
    }

    [Fact]
    public void Catalogue_Price_Change_Does_Not_Alter_Historical_Sale_Snapshots()
    {
        var product = Product.Create(
            _tenantId, "Preethi Mixer", "Mixer Grinder",
            sellPrice: 4000m, purchasePrice: 2800m, gstRate: 18m, hsnCode: "8509",
            createdAt: _now, wholesalePrice: 3400m, minimumSellingPrice: 3500m);

        var variant = ProductVariant.Create(
            _tenantId, product.Id, "PRE-750", "750W",
            sellPrice: 4000m, purchasePrice: 2800m,
            isDefault: true, createdAt: _now,
            wholesalePrice: 3400m, minimumSellingPrice: 3500m);

        var sale = Sale.CreateTaxInvoice(
            _tenantId, _branchId, "B01-FY26-0001", _now,
            customerId: null, customerName: "Walk-in", customerGstin: null,
            totalTaxable: 3389.83m, totalCgst: 305.08m, totalSgst: 305.09m,
            grandTotal: 4000m, discount: 0m, amountPaid: 4000m,
            paymentMode: PaymentMode.Cash, giftDetailsJson: null, description: null,
            createdBy: _userId, createdAt: _now);

        var line = SaleItem.Create(
            _tenantId, sale.Id, product.Id, product.Name, product.Category ?? "Uncategorized",
            qty: 1, pricePerUnit: variant.SellPrice, purchasePriceSnapshot: variant.PurchasePrice,
            hsnSnapshot: product.HsnCode, isGift: false,
            taxable: 3389.83m, cgst: 305.08m, sgst: 305.09m, imei: null,
            productVariantId: variant.Id, priceTier: PriceTier.Retail);
        sale.AddItem(line);

        // Mutate catalogue prices after sale was completed
        product.UpdatePricingTiers(5500m, 4800m, 5000m, 3000m, 18m);
        variant.UpdatePricingTiers(5500m, 4800m, 5000m, 3000m);

        // Historical sale & line snapshot must remain completely immutable
        sale.GrandTotal.Should().Be(4000m);
        line.PricePerUnit.Should().Be(4000m);
        line.Taxable.Should().Be(3389.83m);
        line.PriceTier.Should().Be(PriceTier.Retail);
    }
}
