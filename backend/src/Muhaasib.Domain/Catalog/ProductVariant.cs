using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Catalog;

public class ProductVariant
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid ProductId { get; private set; }
    public string Sku { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public decimal SellPrice { get; private set; }
    public decimal? Mrp { get; private set; }
    public decimal? ExchangePrice { get; private set; }
    public decimal? WholesalePrice { get; private set; }
    public decimal? MinimumSellingPrice { get; private set; }
    public decimal? SavingsSpecialPrice { get; private set; }
    public decimal PurchasePrice { get; private set; }
    public Dictionary<string, string> AttributeValues { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool IsDefault { get; private set; }
    public bool IsActive { get; private set; } = true;
    public string? UnitOfMeasure { get; private set; }
    public bool? AllowDecimalQty { get; private set; }
    public string? SecondaryUnitOfMeasure { get; private set; }
    public decimal? SecondaryToBaseFactor { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public uint RowVersion { get; private set; }

    private ProductVariant() { }

    public static ProductVariant Create(
        Guid tenantId,
        Guid productId,
        string sku,
        string name,
        decimal sellPrice,
        decimal purchasePrice,
        IReadOnlyDictionary<string, string>? attributeValues = null,
        bool isDefault = false,
        DateTimeOffset? createdAt = null,
        decimal? wholesalePrice = null,
        decimal? minimumSellingPrice = null,
        string? unitOfMeasure = null,
        bool? allowDecimalQty = null,
        string? secondaryUnitOfMeasure = null,
        decimal? secondaryToBaseFactor = null,
        decimal? mrp = null,
        decimal? exchangePrice = null)
    {
        var validSku = ValidateSku(sku);
        var validName = ValidateName(name);
        if (sellPrice < 0)
            throw new DomainValidationException("invalid_sell_price", "Sell price cannot be negative.");
        Product.ValidateOptionalPrice(mrp, "invalid_mrp", "MRP");
        Product.ValidateOptionalPrice(exchangePrice, "invalid_exchange_price", "Exchange price");
        if (wholesalePrice is < 0)
            throw new DomainValidationException("invalid_wholesale_price", "Wholesale price cannot be negative.");
        if (minimumSellingPrice is < 0)
            throw new DomainValidationException("invalid_minimum_selling_price", "Minimum selling price cannot be negative.");
        if (purchasePrice < 0)
            throw new DomainValidationException("invalid_purchase_price", "Purchase price cannot be negative.");

        var normalizedUnit = Common.UnitOfMeasure.NormalizeOptional(unitOfMeasure);
        string? normalizedSecondary = null;
        decimal? normalizedFactor = null;
        if (normalizedUnit is not null || secondaryUnitOfMeasure is not null || secondaryToBaseFactor is not null)
        {
            (normalizedSecondary, normalizedFactor) = ValidateVariantSecondaryUnit(
                normalizedUnit, secondaryUnitOfMeasure, secondaryToBaseFactor);
        }

        return new ProductVariant
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProductId = productId,
            Sku = validSku,
            Name = validName,
            SellPrice = sellPrice,
            Mrp = mrp,
            ExchangePrice = exchangePrice,
            WholesalePrice = wholesalePrice,
            MinimumSellingPrice = minimumSellingPrice,
            PurchasePrice = purchasePrice,
            AttributeValues = CloneAttributes(attributeValues),
            IsDefault = isDefault,
            IsActive = true,
            UnitOfMeasure = normalizedUnit,
            AllowDecimalQty = allowDecimalQty,
            SecondaryUnitOfMeasure = normalizedSecondary,
            SecondaryToBaseFactor = normalizedFactor,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow()
        };
    }

    public void Rename(string name) => Name = ValidateName(name);

    public void SetSku(string sku) => Sku = ValidateSku(sku);

    public void UpdatePricing(decimal sellPrice, decimal purchasePrice)
    {
        if (sellPrice < 0 || purchasePrice < 0)
            throw new DomainValidationException("invalid_pricing", "Prices cannot be negative.");
        SellPrice = sellPrice;
        PurchasePrice = purchasePrice;
    }

    public void UpdatePricingTiers(
        decimal sellPrice,
        decimal? wholesalePrice,
        decimal? minimumSellingPrice,
        decimal purchasePrice)
    {
        if (sellPrice < 0 || purchasePrice < 0)
            throw new DomainValidationException("invalid_pricing", "Prices cannot be negative.");
        if (wholesalePrice is < 0)
            throw new DomainValidationException("invalid_wholesale_price", "Wholesale price cannot be negative.");
        if (minimumSellingPrice is < 0)
            throw new DomainValidationException("invalid_minimum_selling_price", "Minimum selling price cannot be negative.");

        SellPrice = sellPrice;
        WholesalePrice = wholesalePrice;
        MinimumSellingPrice = minimumSellingPrice;
        PurchasePrice = purchasePrice;
    }

    public void SetMrpAndExchangePrice(decimal? mrp, decimal? exchangePrice)
    {
        Product.ValidateOptionalPrice(mrp, "invalid_mrp", "MRP");
        Product.ValidateOptionalPrice(exchangePrice, "invalid_exchange_price", "Exchange price");
        Mrp = mrp;
        ExchangePrice = exchangePrice;
    }

    public void SetSavingsSpecialPrice(decimal? specialPrice)
    {
        SavingsSpecialPrice = Product.ValidateAndReturnSavingsSpecialPrice(specialPrice);
    }

    public void SetAttributeValues(IReadOnlyDictionary<string, string>? attributeValues)
        => AttributeValues = CloneAttributes(attributeValues);

    public void SetDefault(bool isDefault) => IsDefault = isDefault;
    public void Activate() => IsActive = true;
    public void Deactivate() => IsActive = false;

    public void ConfigureUnitOfMeasureOverride(
        string? unitOfMeasure,
        bool? allowDecimalQty,
        string? secondaryUnitOfMeasure,
        decimal? secondaryToBaseFactor,
        Product parentProduct)
    {
        var normalizedUnit = Common.UnitOfMeasure.NormalizeOptional(unitOfMeasure);
        if (parentProduct.IsSerialized && allowDecimalQty == true)
        {
            throw new DomainValidationException(
                "serialized_product_decimal_not_allowed",
                "Variants of serialized products cannot allow decimal quantities.");
        }

        var effectiveBaseForValidation = normalizedUnit ?? parentProduct.UnitOfMeasure;
        var (normalizedSecondary, normalizedFactor) = QuantityRules.ValidateSecondaryUnit(
            effectiveBaseForValidation,
            secondaryUnitOfMeasure,
            secondaryToBaseFactor);

        UnitOfMeasure = normalizedUnit;
        AllowDecimalQty = allowDecimalQty;
        SecondaryUnitOfMeasure = normalizedSecondary;
        SecondaryToBaseFactor = normalizedFactor;
    }

    private static (string? SecondaryUnit, decimal? SecondaryToBaseFactor) ValidateVariantSecondaryUnit(
        string? normalizedBaseUnit,
        string? secondaryUnit,
        decimal? secondaryToBaseFactor)
    {
        var normalizedSecondary = Common.UnitOfMeasure.NormalizeOptional(secondaryUnit);
        if (normalizedSecondary is null && secondaryToBaseFactor is null)
        {
            return (null, null);
        }

        if (normalizedBaseUnit is not null)
        {
            return QuantityRules.ValidateSecondaryUnit(normalizedBaseUnit, normalizedSecondary, secondaryToBaseFactor);
        }

        if (normalizedSecondary is null || secondaryToBaseFactor is null)
        {
            throw new DomainValidationException(
                "invalid_unit_conversion_factor",
                "Both secondary unit of measure and conversion factor must be specified together.");
        }

        QuantityRules.EnsureValidPrecision(secondaryToBaseFactor.Value, "Unit conversion factor", "invalid_unit_conversion_factor");
        if (secondaryToBaseFactor.Value <= 0m)
        {
            throw new DomainValidationException(
                "invalid_unit_conversion_factor",
                "Unit conversion factor must be greater than zero.");
        }

        return (normalizedSecondary, secondaryToBaseFactor.Value);
    }

    private static string ValidateSku(string sku)
    {
        var trimmed = sku?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length > 64)
        {
            throw new DomainValidationException(
                "invalid_variant_sku",
                "Variant SKU is required and must be 64 characters or fewer.");
        }

        return trimmed;
    }

    private static string ValidateName(string name)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length > 150)
        {
            throw new DomainValidationException(
                "invalid_variant_name",
                "Variant name is required and must be 150 characters or fewer.");
        }

        return trimmed;
    }

    private static Dictionary<string, string> CloneAttributes(IReadOnlyDictionary<string, string>? values)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (values == null) return dict;

        foreach (var (k, v) in values)
        {
            if (!string.IsNullOrWhiteSpace(k) && !string.IsNullOrWhiteSpace(v))
            {
                dict[k.Trim().ToLowerInvariant()] = v.Trim();
            }
        }

        return dict;
    }

    public static ProductVariant Rehydrate(
        Guid id,
        Guid tenantId,
        Guid productId,
        string sku,
        string name,
        decimal sellPrice,
        decimal purchasePrice,
        IReadOnlyDictionary<string, string>? attributeValues,
        bool isDefault,
        bool isActive,
        DateTimeOffset createdAt,
        decimal? wholesalePrice = null,
        decimal? minimumSellingPrice = null,
        decimal? savingsSpecialPrice = null,
        string? unitOfMeasure = null,
        bool? allowDecimalQty = null,
        string? secondaryUnitOfMeasure = null,
        decimal? secondaryToBaseFactor = null,
        decimal? mrp = null,
        decimal? exchangePrice = null)
    {
        if (sellPrice < 0)
            throw new DomainValidationException("invalid_sell_price", "Sell price cannot be negative.");
        Product.ValidateOptionalPrice(mrp, "invalid_mrp", "MRP");
        Product.ValidateOptionalPrice(exchangePrice, "invalid_exchange_price", "Exchange price");
        if (wholesalePrice is < 0)
            throw new DomainValidationException("invalid_wholesale_price", "Wholesale price cannot be negative.");
        if (minimumSellingPrice is < 0)
            throw new DomainValidationException("invalid_minimum_selling_price", "Minimum selling price cannot be negative.");
        var validatedSpecialPrice = Product.ValidateAndReturnSavingsSpecialPrice(savingsSpecialPrice);
        if (purchasePrice < 0)
            throw new DomainValidationException("invalid_purchase_price", "Purchase price cannot be negative.");

        var normalizedUnit = Common.UnitOfMeasure.NormalizeOptional(unitOfMeasure);
        string? normalizedSecondary = null;
        decimal? normalizedFactor = null;
        if (normalizedUnit is not null || secondaryUnitOfMeasure is not null || secondaryToBaseFactor is not null)
        {
            (normalizedSecondary, normalizedFactor) = ValidateVariantSecondaryUnit(
                normalizedUnit, secondaryUnitOfMeasure, secondaryToBaseFactor);
        }

        return new ProductVariant
        {
            Id = id,
            TenantId = tenantId,
            ProductId = productId,
            Sku = sku,
            Name = name,
            SellPrice = sellPrice,
            Mrp = mrp,
            ExchangePrice = exchangePrice,
            WholesalePrice = wholesalePrice,
            MinimumSellingPrice = minimumSellingPrice,
            SavingsSpecialPrice = validatedSpecialPrice,
            PurchasePrice = purchasePrice,
            AttributeValues = CloneAttributes(attributeValues),
            IsDefault = isDefault,
            IsActive = isActive,
            UnitOfMeasure = normalizedUnit,
            AllowDecimalQty = allowDecimalQty,
            SecondaryUnitOfMeasure = normalizedSecondary,
            SecondaryToBaseFactor = normalizedFactor,
            CreatedAt = createdAt
        };
    }
}
