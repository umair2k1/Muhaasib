using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Catalog;

public class Product
{
    public const int MaxWarrantyMonths = 1200;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string Name { get; private set; } = default!;
    public Guid? CategoryId { get; private set; }
    public string Category { get; private set; } = default!;
    public decimal SellPrice { get; private set; }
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
    public DateTimeOffset CreatedAt { get; private set; }
    public uint RowVersion { get; private set; }

    private readonly List<ProductVariant> _variants = new();
    public IReadOnlyCollection<ProductVariant> Variants => _variants.AsReadOnly();

    private Product() { }

    public static Product Create(Guid tenantId, string name, string category, decimal sellPrice,
        decimal purchasePrice, decimal gstRate, string? hsnCode, DateTimeOffset? createdAt = null,
        Guid? categoryId = null, IReadOnlyDictionary<string, string>? attributeValues = null,
        decimal? wholesalePrice = null, decimal? minimumSellingPrice = null,
        bool isSerialized = false, int? warrantyMonths = null, bool requiresSerialForWarranty = true)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Product name is required.", nameof(name));
        var trimmedCategory = category?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedCategory) || trimmedCategory.Length > 100)
            throw new DomainValidationException("invalid_product_category",
                "Product category is required and must be 100 characters or fewer.");
        if (sellPrice < 0) throw new DomainValidationException("invalid_sell_price", "Sell price cannot be negative.");
        if (wholesalePrice is < 0) throw new DomainValidationException("invalid_wholesale_price", "Wholesale price cannot be negative.");
        if (minimumSellingPrice is < 0) throw new DomainValidationException("invalid_minimum_selling_price", "Minimum selling price cannot be negative.");
        if (purchasePrice < 0) throw new DomainValidationException("invalid_purchase_price", "Purchase price cannot be negative.");
        if (gstRate < 0) throw new DomainValidationException("invalid_gst_rate", "GST rate cannot be negative.");
        if (warrantyMonths is < 0 or > MaxWarrantyMonths) throw new DomainValidationException("invalid_warranty_months", $"Warranty months must be between 0 and {MaxWarrantyMonths}.");

        return new Product
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Name = name.Trim(),
            CategoryId = categoryId,
            Category = trimmedCategory,
            SellPrice = sellPrice,
            WholesalePrice = wholesalePrice,
            MinimumSellingPrice = minimumSellingPrice,
            PurchasePrice = purchasePrice,
            GstRate = gstRate,
            HsnCode = hsnCode,
            AttributeValues = CloneAttributes(attributeValues),
            IsSerialized = isSerialized,
            WarrantyMonths = warrantyMonths,
            RequiresSerialForWarranty = requiresSerialForWarranty,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow()
        };
    }

    public static Product Rehydrate(
        Guid id, Guid tenantId, string name, string category, decimal sellPrice,
        decimal purchasePrice, decimal gstRate, bool isTaxable,
        string? hsnCode, string? description, bool isActive, DateTimeOffset createdAt,
        decimal? wholesalePrice = null, decimal? minimumSellingPrice = null,
        bool isSerialized = false, int? warrantyMonths = null, bool requiresSerialForWarranty = true,
        decimal? savingsSpecialPrice = null)
    {
        return new Product
        {
            Id = id,
            TenantId = tenantId,
            Name = name,
            Category = category,
            SellPrice = sellPrice,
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

    public void SetCategory(string category, Guid? categoryId = null)
    {
        var trimmedCategory = category?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedCategory) || trimmedCategory.Length > 100)
            throw new DomainValidationException("invalid_product_category",
                "Product category is required and must be 100 characters or fewer.");
        Category = trimmedCategory;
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
        IsSerialized = isSerialized;
        WarrantyMonths = warrantyMonths;
        RequiresSerialForWarranty = requiresSerialForWarranty;
    }

    public void Deactivate() => IsActive = false;
    public void Activate() => IsActive = true;
}
