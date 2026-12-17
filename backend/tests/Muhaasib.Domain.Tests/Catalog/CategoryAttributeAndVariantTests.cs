using FluentAssertions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Tests.Catalog;

public class CategoryAttributeAndVariantTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid ProductId = Guid.NewGuid();

    [Fact]
    public void ProductCategory_Should_Reject_Duplicate_Attribute_Keys()
    {
        var category = ProductCategory.Create(TenantId, "Pressure Cooker");
        category.AddAttribute(new CategoryAttributeSpec("capacity", "Capacity", AttributeDataTypes.Number, true, "L"));

        var act = () => category.AddAttribute(
            new CategoryAttributeSpec("CAPACITY", "Capacity Litres", AttributeDataTypes.Number, true, "L"));

        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("duplicate_category_attribute_key");
    }

    [Fact]
    public void CategoryAttribute_Enum_Without_AllowedValues_Should_Fail()
    {
        var category = ProductCategory.Create(TenantId, "Mixer Grinder");

        var act = () => category.AddAttribute(
            new CategoryAttributeSpec("body_type", "Body Type", AttributeDataTypes.Enum, true));

        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("enum_allowed_values_required");
    }

    [Fact]
    public void Validator_Should_Reject_Missing_Required_Attribute()
    {
        var category = BuildPressureCookerCategory();

        var act = () => CategoryAttributeValidator.ValidateAndNormalize(
            category.Attributes,
            new Dictionary<string, string?> { ["capacity"] = "5" });

        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("missing_required_attribute");
    }

    [Fact]
    public void Validator_Should_Validate_Number_Date_And_Normalize_Enum()
    {
        var category = BuildPressureCookerCategory();

        var result = CategoryAttributeValidator.ValidateAndNormalize(
            category.Attributes,
            new Dictionary<string, string?>
            {
                ["capacity"] = "5.0",
                ["material"] = "stainless steel",
                ["launch_date"] = "2026-06-15"
            });

        result["capacity"].Should().Be("5.0");
        result["material"].Should().Be("Stainless Steel");
        result["launch_date"].Should().Be("2026-06-15");
    }

    [Fact]
    public void Validator_Should_Reject_Invalid_Number_And_Unknown_Key()
    {
        var category = BuildPressureCookerCategory();

        var invalidNum = () => CategoryAttributeValidator.ValidateAndNormalize(
            category.Attributes,
            new Dictionary<string, string?>
            {
                ["capacity"] = "five",
                ["material"] = "Stainless Steel"
            });

        invalidNum.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_attribute_value");

        var unknownKey = () => CategoryAttributeValidator.ValidateAndNormalize(
            category.Attributes,
            new Dictionary<string, string?>
            {
                ["capacity"] = "5",
                ["material"] = "Stainless Steel",
                ["imei"] = "12345"
            });

        unknownKey.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("unknown_category_attribute");
    }

    [Fact]
    public void ProductVariant_Should_Enforce_Sku_And_Price_Invariants()
    {
        var act = () => ProductVariant.Create(TenantId, ProductId, " ", "3L", 100m, 80m);
        act.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_variant_sku");

        var negPrice = () => ProductVariant.Create(TenantId, ProductId, "SKU-1", "3L", -1m, 80m);
        negPrice.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_sell_price");
    }

    private static ProductCategory BuildPressureCookerCategory()
    {
        var category = ProductCategory.Create(TenantId, "Pressure Cooker");
        category.AddAttribute(new CategoryAttributeSpec("capacity", "Capacity", AttributeDataTypes.Number, true, "L"));
        category.AddAttribute(new CategoryAttributeSpec(
            "material",
            "Material",
            AttributeDataTypes.Enum,
            true,
            null,
            new[] { "Stainless Steel", "Hard Anodized" }));
        category.AddAttribute(new CategoryAttributeSpec("launch_date", "Launch Date", AttributeDataTypes.Date, false));
        return category;
    }
}
