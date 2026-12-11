using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Catalog;

public class Product
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string Name { get; private set; } = default!;
    public string Category { get; private set; } = default!;
    public decimal SellPrice { get; private set; }
    public decimal PurchasePrice { get; private set; }
    public decimal GstRate { get; private set; } = 18m;
    public bool IsTaxable { get; private set; } = true;
    public bool IsMarginScheme { get; private set; }
    public string? HsnCode { get; private set; }
    public string? Description { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; private set; }

    private Product() { }

    public static Product Create(Guid tenantId, string name, string category, decimal sellPrice,
        decimal purchasePrice, decimal gstRate, string? hsnCode, DateTimeOffset? createdAt = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Product name is required.", nameof(name));
        if (!ProductCategory.IsValid(category))
            throw new DomainValidationException("invalid_product_category", $"Unknown category '{category}'.");
        if (sellPrice < 0) throw new DomainValidationException("invalid_sell_price", "Sell price cannot be negative.");
        if (purchasePrice < 0) throw new DomainValidationException("invalid_purchase_price", "Purchase price cannot be negative.");
        if (gstRate < 0) throw new DomainValidationException("invalid_gst_rate", "GST rate cannot be negative.");

        return new Product
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Name = name.Trim(),
            Category = category,
            SellPrice = sellPrice,
            PurchasePrice = purchasePrice,
            GstRate = gstRate,
            HsnCode = hsnCode,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow()
        };
    }

    public static Product Rehydrate(
        Guid id, Guid tenantId, string name, string category, decimal sellPrice,
        decimal purchasePrice, decimal gstRate, bool isTaxable, bool isMarginScheme,
        string? hsnCode, string? description, bool isActive, DateTimeOffset createdAt)
    {
        return new Product
        {
            Id = id,
            TenantId = tenantId,
            Name = name,
            Category = category,
            SellPrice = sellPrice,
            PurchasePrice = purchasePrice,
            GstRate = gstRate,
            IsTaxable = isTaxable,
            IsMarginScheme = isMarginScheme,
            HsnCode = hsnCode,
            Description = description,
            IsActive = isActive,
            CreatedAt = createdAt
        };
    }

    public void SetMarginScheme(bool enabled)
    {
        if (enabled && Category != ProductCategory.UsedPhone)
            throw new DomainValidationException("margin_scheme_invalid_category",
                "Margin scheme can only be enabled for Used Phone items.");
        IsMarginScheme = enabled;
    }

    public void UpdatePricing(decimal sellPrice, decimal purchasePrice, decimal gstRate)
    {
        if (sellPrice < 0 || purchasePrice < 0 || gstRate < 0)
            throw new DomainValidationException("invalid_pricing", "Prices and GST rate cannot be negative.");
        SellPrice = sellPrice; PurchasePrice = purchasePrice; GstRate = gstRate;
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

    public void SetTaxable(bool isTaxable) => IsTaxable = isTaxable;

    public void SetHsnCode(string? hsnCode) => HsnCode = hsnCode;

    public void Deactivate() => IsActive = false;
    public void Activate() => IsActive = true;
}
