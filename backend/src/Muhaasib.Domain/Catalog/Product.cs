using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Catalog;

public class Product
{
    public const int MaxWarrantyMonths = 1200;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string Name { get; private set; } = default!;
    public Guid? CategoryId { get; private set; }
    public string? Category { get; private set; }
    public decimal SellPrice { get; private set; }
    public decimal? Mrp { get; private set; }
    public decimal? ExchangePrice { get; private set; }
    public decimal? WholesalePrice { get; private set; }
    public decimal? MinimumSellingPrice { get; private set; }
    public decimal? SavingsSpecialPrice { get; private set; }
    public decimal PurchasePrice { get; private set; }
    public decimal GstRate { get; private set; } = 18m;
    public bool IsTaxable { get; private set; } = true;
    public string? HsnCode { get; private set; }
    public string? Description { get; private set; }
    public Dictionary<string, string> AttributeValues { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool IsActive { get; private set; } = true;
    public bool IsSerialized { get; private set; }
    public int? WarrantyMonths { get; private set; }
    public bool RequiresSerialForWarranty { get; private set; } = true;
    public string UnitOfMeasure { get; private set; } = Common.UnitOfMeasure.Pcs;
    public bool AllowDecimalQty { get; private set; }
    public string? SecondaryUnitOfMeasure { get; private set; }
    public decimal? SecondaryToBaseFactor { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public uint RowVersion { get; private set; }

    private readonly List<ProductVariant> _variants = new();
    public IReadOnlyCollection<ProductVariant> Variants => _variants.AsReadOnly();

    private Product() { }

    public static Product Create(Guid tenantId, string name, string? category, decimal sellPrice,
        decimal purchasePrice, decimal gstRate, string? hsnCode, DateTimeOffset? createdAt = null,
        Guid? categoryId = null, IReadOnlyDictionary<string, string>? attributeValues = null,
        decimal? wholesalePrice = null, decimal? minimumSellingPrice = null,
        bool isSerialized = false, int? warrantyMonths = null, bool requiresSerialForWarranty = true,
        string? unitOfMeasure = null, bool allowDecimalQty = false,
        string? secondaryUnitOfMeasure = null, decimal? secondaryToBaseFactor = null,
        decimal? mrp = null, decimal? exchangePrice = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Product name is required.", nameof(name));
        var normalizedCategory = NormalizeOptionalCategory(category);
        if (sellPrice < 0) throw new DomainValidationException("invalid_sell_price", "Sell price cannot be negative.");
        ValidateOptionalPrice(mrp, "invalid_mrp", "MRP");
        ValidateOptionalPrice(exchangePrice, "invalid_exchange_price", "Exchange price");
        if (wholesalePrice is < 0) throw new DomainValidationException("invalid_wholesale_price", "Wholesale price cannot be negative.");
        if (minimumSellingPrice is < 0) throw new DomainValidationException("invalid_minimum_selling_price", "Minimum selling price cannot be negative.");
        if (purchasePrice < 0) throw new DomainValidationException("invalid_purchase_price", "Purchase price cannot be negative.");
        if (gstRate < 0) throw new DomainValidationException("invalid_gst_rate", "GST rate cannot be negative.");
        if (warrantyMonths is < 0 or > MaxWarrantyMonths) throw new DomainValidationException("invalid_warranty_months", $"Warranty months must be between 0 and {MaxWarrantyMonths}.");
        var normalizedUom = Common.UnitOfMeasure.Normalize(unitOfMeasure);
        if (isSerialized && allowDecimalQty)
            throw new DomainValidationException(
                "serialized_product_decimal_not_allowed",
                "Serialized products cannot allow decimal quantities.");
        var (normalizedSecondary, normalizedFactor) = QuantityRules.ValidateSecondaryUnit(
            normalizedUom, secondaryUnitOfMeasure, secondaryToBaseFactor);

        return new Product
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Name = name.Trim(),
            CategoryId = categoryId,
            Category = normalizedCategory,
            SellPrice = sellPrice,
            Mrp = mrp,
            ExchangePrice = exchangePrice,
            WholesalePrice = wholesalePrice,
            MinimumSellingPrice = minimumSellingPrice,
            PurchasePrice = purchasePrice,
            GstRate = gstRate,
            HsnCode = hsnCode,
            AttributeValues = CloneAttributes(attributeValues),
            IsSerialized = isSerialized,
            WarrantyMonths = warrantyMonths,
            RequiresSerialForWarranty = requiresSerialForWarranty,
            UnitOfMeasure = normalizedUom,
            AllowDecimalQty = allowDecimalQty,
            SecondaryUnitOfMeasure = normalizedSecondary,
            SecondaryToBaseFactor = normalizedFactor,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow()
        };
    }

    public static Product Rehydrate(
        Guid id, Guid tenantId, string name, string? category, decimal sellPrice,
        decimal purchasePrice, decimal gstRate, bool isTaxable,
        string? hsnCode, string? description, bool isActive, DateTimeOffset createdAt,
        decimal? wholesalePrice = null, decimal? minimumSellingPrice = null,
        bool isSerialized = false, int? warrantyMonths = null, bool requiresSerialForWarranty = true,
        decimal? savingsSpecialPrice = null,
        string? unitOfMeasure = null, bool allowDecimalQty = false,
        string? secondaryUnitOfMeasure = null, decimal? secondaryToBaseFactor = null,
        decimal? mrp = null, decimal? exchangePrice = null,
        Guid? categoryId = null)
    {
        ValidateOptionalPrice(mrp, "invalid_mrp", "MRP");
        ValidateOptionalPrice(exchangePrice, "invalid_exchange_price", "Exchange price");
        return new Product
        {
            Id = id,
            TenantId = tenantId,
            Name = name,
            CategoryId = categoryId,
            Category = NormalizeOptionalCategory(category),
            SellPrice = sellPrice,
            Mrp = mrp,
            ExchangePrice = exchangePrice,
            WholesalePrice = wholesalePrice,
            MinimumSellingPrice = minimumSellingPrice,
            SavingsSpecialPrice = ValidateAndReturnSavingsSpecialPrice(savingsSpecialPrice),
            PurchasePrice = purchasePrice,
            GstRate = gstRate,
            IsTaxable = isTaxable,
            HsnCode = hsnCode,
            Description = description,
            IsActive = isActive,
            IsSerialized = isSerialized,
            WarrantyMonths = warrantyMonths,
            RequiresSerialForWarranty = requiresSerialForWarranty,
            UnitOfMeasure = string.IsNullOrWhiteSpace(unitOfMeasure) ? Common.UnitOfMeasure.Pcs : unitOfMeasure,
            AllowDecimalQty = allowDecimalQty,
            SecondaryUnitOfMeasure = secondaryUnitOfMeasure,
            SecondaryToBaseFactor = secondaryToBaseFactor,
            CreatedAt = createdAt
        };
    }

    public void UpdatePricing(decimal sellPrice, decimal purchasePrice, decimal gstRate)
    {
        if (sellPrice < 0 || purchasePrice < 0 || gstRate < 0)
            throw new DomainValidationException("invalid_pricing", "Prices and GST rate cannot be negative.");
        SellPrice = sellPrice; PurchasePrice = purchasePrice; GstRate = gstRate;
    }

    public void UpdatePricingTiers(decimal sellPrice, decimal? wholesalePrice, decimal? minimumSellingPrice, decimal purchasePrice, decimal gstRate)
    {
        if (sellPrice < 0 || purchasePrice < 0 || gstRate < 0)
            throw new DomainValidationException("invalid_pricing", "Prices and GST rate cannot be negative.");
        if (wholesalePrice is < 0)
            throw new DomainValidationException("invalid_wholesale_price", "Wholesale price cannot be negative.");
        if (minimumSellingPrice is < 0)
            throw new DomainValidationException("invalid_minimum_selling_price", "Minimum selling price cannot be negative.");

        SellPrice = sellPrice;
        WholesalePrice = wholesalePrice;
        MinimumSellingPrice = minimumSellingPrice;
        PurchasePrice = purchasePrice;
        GstRate = gstRate;
    }

    public void SetMrpAndExchangePrice(decimal? mrp, decimal? exchangePrice)
    {
        ValidateOptionalPrice(mrp, "invalid_mrp", "MRP");
        ValidateOptionalPrice(exchangePrice, "invalid_exchange_price", "Exchange price");
        Mrp = mrp;
        ExchangePrice = exchangePrice;
    }

    public static void ValidateOptionalPrice(decimal? price, string errorCode, string label)
    {
        if (price is < 0)
            throw new DomainValidationException(errorCode, $"{label} cannot be negative.");
        if (price.HasValue && decimal.Round(price.Value, 2) != price.Value)
            throw new DomainValidationException(errorCode, $"{label} cannot have more than 2 decimal places.");
    }

    public static string? NormalizeOptionalCategory(string? category)
    {
        if (string.IsNullOrWhiteSpace(category))
            return null;
        var trimmed = category.Trim();
        if (trimmed.Length > 100)
            throw new DomainValidationException("invalid_product_category",
                "Product category must be 100 characters or fewer.");
        return trimmed;
    }

    public void SetSavingsSpecialPrice(decimal? specialPrice)
    {
        SavingsSpecialPrice = ValidateAndReturnSavingsSpecialPrice(specialPrice);
    }

    public static decimal? ValidateAndReturnSavingsSpecialPrice(decimal? specialPrice)
    {
        if (specialPrice is < 0)
            throw new DomainValidationException("invalid_savings_special_price", "Savings special price cannot be negative.");
        if (specialPrice.HasValue && decimal.Round(specialPrice.Value, 2) != specialPrice.Value)
            throw new DomainValidationException("invalid_savings_special_price", "Savings special price cannot have more than 2 decimal places.");
        return specialPrice;
    }

    public void UpdateDescription(string? description)
    {
        Description = description;
    }

    public void Rename(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Product name is required.", nameof(name));
        Name = name.Trim();
    }

    public void SetCategory(string? category, Guid? categoryId = null)
    {
        Category = NormalizeOptionalCategory(category);
        CategoryId = categoryId;
    }

    public void SetAttributeValues(IReadOnlyDictionary<string, string>? attributeValues)
        => AttributeValues = CloneAttributes(attributeValues);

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

    public void SetTaxable(bool isTaxable) => IsTaxable = isTaxable;

    public void SetHsnCode(string? hsnCode) => HsnCode = hsnCode;

    public void ConfigureSerializationAndWarranty(bool isSerialized, int? warrantyMonths, bool requiresSerialForWarranty)
    {
        if (warrantyMonths is < 0 or > MaxWarrantyMonths)
            throw new DomainValidationException("invalid_warranty_months", $"Warranty months must be between 0 and {MaxWarrantyMonths}.");
        if (isSerialized && AllowDecimalQty)
            throw new DomainValidationException(
                "serialized_product_decimal_not_allowed",
                "Serialized products cannot allow decimal quantities.");
        if (isSerialized && _variants.Any(v => v.AllowDecimalQty == true))
            throw new DomainValidationException(
                "serialized_product_decimal_not_allowed",
                "Cannot mark product as serialized while any variant allows decimal quantities.");
        IsSerialized = isSerialized;
        WarrantyMonths = warrantyMonths;
        RequiresSerialForWarranty = requiresSerialForWarranty;
    }

    public void ConfigureUnitOfMeasure(
        string? unitOfMeasure,
        bool allowDecimalQty,
        string? secondaryUnitOfMeasure = null,
        decimal? secondaryToBaseFactor = null)
    {
        var normalizedUom = Common.UnitOfMeasure.Normalize(unitOfMeasure);
        if (IsSerialized && allowDecimalQty)
            throw new DomainValidationException(
                "serialized_product_decimal_not_allowed",
                "Serialized products cannot allow decimal quantities.");
        var (normalizedSecondary, normalizedFactor) = QuantityRules.ValidateSecondaryUnit(
            normalizedUom, secondaryUnitOfMeasure, secondaryToBaseFactor);

        UnitOfMeasure = normalizedUom;
        AllowDecimalQty = allowDecimalQty;
        SecondaryUnitOfMeasure = normalizedSecondary;
        SecondaryToBaseFactor = normalizedFactor;
    }

    public EffectiveUom ResolveEffectiveUom(ProductVariant? variant = null)
    {
        if (variant is null)
        {
            return new EffectiveUom(
                BaseUnit: UnitOfMeasure,
                AllowDecimalQty: !IsSerialized && AllowDecimalQty,
                SecondaryUnit: SecondaryUnitOfMeasure,
                SecondaryToBaseFactor: SecondaryToBaseFactor);
        }

        var overridesBase = !string.IsNullOrWhiteSpace(variant.UnitOfMeasure);
        var baseUnit = overridesBase ? variant.UnitOfMeasure! : UnitOfMeasure;
        var allowDecimal = !IsSerialized && (variant.AllowDecimalQty ?? AllowDecimalQty);

        string? secondaryUnit;
        decimal? secondaryFactor;
        if (!string.IsNullOrWhiteSpace(variant.SecondaryUnitOfMeasure) && variant.SecondaryToBaseFactor is > 0m)
        {
            secondaryUnit = variant.SecondaryUnitOfMeasure;
            secondaryFactor = variant.SecondaryToBaseFactor;
        }
        else if (overridesBase)
        {
            secondaryUnit = null;
            secondaryFactor = null;
        }
        else
        {
            secondaryUnit = SecondaryUnitOfMeasure;
            secondaryFactor = SecondaryToBaseFactor;
        }

        return new EffectiveUom(baseUnit, allowDecimal, secondaryUnit, secondaryFactor);
    }

    public void Deactivate() => IsActive = false;
    public void Activate() => IsActive = true;
}
