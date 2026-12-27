using FluentAssertions;
using Muhaasib.Application.Catalog.Barcodes;
using Muhaasib.Application.Purchasing;
using Muhaasib.Application.Purchasing.CreatePurchaseInvoice;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Tests.Catalog;

public class NewPricingHsnAndValidationTests
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly DateTimeOffset _now = new(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Product_Allows_Optional_Category_And_Mrp_And_ExchangePrice_Without_Cross_Price_Blocks()
    {
        var product = Product.Create(
            _tenantId, "Steel Mug", category: "   ",
            sellPrice: 600m, purchasePrice: 300m, gstRate: 18m, hsnCode: "73239390",
            createdAt: _now, minimumSellingPrice: 500m, mrp: 499m, exchangePrice: 400m);

        product.Category.Should().BeNull();
        product.SellPrice.Should().Be(600m); // sellPrice > mrp allowed
        product.Mrp.Should().Be(499m);
        product.ExchangePrice.Should().Be(400m); // exchangePrice < minimumSellingPrice allowed

        product.SetMrpAndExchangePrice(null, 350m);
        product.Mrp.Should().BeNull();
        product.ExchangePrice.Should().Be(350m);

        var negMrp = () => product.SetMrpAndExchangePrice(-1m, null);
        negMrp.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_mrp");

        var threeDecimals = () => product.SetMrpAndExchangePrice(null, 100.123m);
        threeDecimals.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_exchange_price");
    }

    [Fact]
    public void PriceTier_Accepts_Exchange()
    {
        PriceTier.Normalize("exchange").Should().Be(PriceTier.Exchange);
    }

    [Fact]
    public void HsnReferenceCatalog_Suggests_Indian_Kitchenware_Codes()
    {
        HsnReferenceCatalog.Suggest("THERMOSTEEL AURA 750", null, null)?.HsnCode.Should().Be("96170011");
        HsnReferenceCatalog.Suggest("LAOPALA CUP SET", null, null)?.HsnCode.Should().Be("70134900");
        HsnReferenceCatalog.Suggest("MIL PRO PRESSURE COOKER 3LTR", null, null)?.HsnCode.Should().Be("76151011");
        HsnReferenceCatalog.Suggest("COZYSIP MUG 250ML", "APEX", "Household")?.HsnCode.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void CreatePurchaseInvoiceValidator_Enforces_ProductId_Xor_NewProduct()
    {
        var validator = new CreatePurchaseInvoiceValidator();
        var baseCmd = new CreatePurchaseInvoiceCommand(
            PurchaseDate: new DateOnly(2026, 12, 27),
            Lines:
            [
                new PurchaseInvoiceLineInput(
                    ProductId: null,
                    Qty: 2,
                    PurchaseRate: 250m,
                    NewProduct: new InlineNewProductInput(Name: "Apex Cozysip Mug", Barcode: "8906191452821", Mrp: 499m, GstRate: 18m))
            ]);
        validator.Validate(baseCmd).IsValid.Should().BeTrue();

        var bothSet = baseCmd with
        {
            Lines =
            [
                new PurchaseInvoiceLineInput(
                    ProductId: Guid.NewGuid(),
                    Qty: 1,
                    PurchaseRate: 100m,
                    NewProduct: new InlineNewProductInput(Name: "Duplicate"))
            ]
        };
        validator.Validate(bothSet).IsValid.Should().BeFalse();

        var neitherSet = baseCmd with
        {
            Lines = [new PurchaseInvoiceLineInput(ProductId: null, Qty: 1, PurchaseRate: 100m)]
        };
        validator.Validate(neitherSet).IsValid.Should().BeFalse();

        var emptyNewName = baseCmd with
        {
            Lines =
            [
                new PurchaseInvoiceLineInput(ProductId: null, Qty: 1, PurchaseRate: 100m, NewProduct: new InlineNewProductInput(Name: "   "))
            ]
        };
        validator.Validate(emptyNewName).IsValid.Should().BeFalse();
    }

    [Fact]
    public void CheckoutValidator_Validates_InvoiceDiscountPercent()
    {
        var validator = new CheckoutValidator();
        var validPct = new CheckoutCommand(
            Lines: [new CheckoutCartLine(Guid.NewGuid(), 1, null, false, null, PriceTier: PriceTier.Exchange)],
            CustomerId: null,
            WalkInCustomerName: "Walk-in",
            InvoiceDiscount: 0m,
            InvoiceType: "TaxInvoice",
            Payments: [new CheckoutPayment("Cash", 500m)],
            Description: null,
            InvoiceDiscountPercent: 10m);
        validator.Validate(validPct).IsValid.Should().BeTrue();

        var over100 = validPct with { InvoiceDiscountPercent = 101m };
        validator.Validate(over100).IsValid.Should().BeFalse();

        var bothSet = validPct with { InvoiceDiscount = 50m, InvoiceDiscountPercent = 10m };
        validator.Validate(bothSet).IsValid.Should().BeFalse();
    }
}
