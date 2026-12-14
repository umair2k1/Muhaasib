using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Tests.Catalog;

public class ProductTests
{
    private static readonly Guid TenantId = Guid.NewGuid();

    [Fact]
    public void Create_CustomKitchenwareCategory_SucceedsAndTrimsCategory()
    {
        var product = Product.Create(
            tenantId: TenantId,
            name: "Prestige 5L Cooker",
            category: "  Pressure Cooker  ",
            sellPrice: 3490m,
            purchasePrice: 2600m,
            gstRate: 18m,
            hsnCode: "76151011");

        Assert.Equal("Pressure Cooker", product.Category);
        Assert.Equal("76151011", product.HsnCode);
        Assert.Equal(18m, product.GstRate);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_EmptyOrWhitespaceCategory_ThrowsDomainValidationException(string category)
    {
        var ex = Assert.Throws<DomainValidationException>(() => Product.Create(
            tenantId: TenantId,
            name: "Unknown Item",
            category: category,
            sellPrice: 1500m,
            purchasePrice: 800m,
            gstRate: 18m,
            hsnCode: null));

        Assert.Equal("invalid_product_category", ex.Code);
    }

    [Fact]
    public void Create_CategoryExceedingMaxLength_ThrowsDomainValidationException()
    {
        var tooLong = new string('A', 101);
        var ex = Assert.Throws<DomainValidationException>(() =>
            Product.Create(TenantId, "Long Cat Item", tooLong, 100m, 50m, 18m, null));

        Assert.Equal("invalid_product_category", ex.Code);
    }

    [Theory]
    [InlineData(-10, 50, 18, "invalid_sell_price")]
    [InlineData(100, -5, 18, "invalid_purchase_price")]
    [InlineData(100, 50, -1, "invalid_gst_rate")]
    public void Create_NegativePricingOrGst_ThrowsDomainValidationException(
        decimal sellPrice, decimal purchasePrice, decimal gstRate, string expectedCode)
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            Product.Create(TenantId, "Test Product", "Cookware", sellPrice, purchasePrice, gstRate, null));

        Assert.Equal(expectedCode, ex.Code);
    }
}
