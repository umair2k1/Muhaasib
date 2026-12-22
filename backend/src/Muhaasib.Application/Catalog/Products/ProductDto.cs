namespace Muhaasib.Application.Catalog.Products;

public record ProductVariantDto(
    Guid Id,
    Guid ProductId,
    string Sku,
    string Name,
    decimal SellPrice,
    decimal PurchasePrice,
    IReadOnlyDictionary<string, string> AttributeValues,
    bool IsDefault,
    bool IsActive,
    decimal? WholesalePrice = null,
    decimal? MinimumSellingPrice = null,
    decimal? SavingsSpecialPrice = null);

public record ProductVariantInput(
    string Sku,
    string Name,
    decimal SellPrice,
    decimal PurchasePrice,
    IReadOnlyDictionary<string, string?>? AttributeValues = null,
    bool IsDefault = false,
    decimal? WholesalePrice = null,
    decimal? MinimumSellingPrice = null,
    decimal? SavingsSpecialPrice = null);

public record ProductDto(
    Guid Id,
    string Name,
    string Category,
    decimal SellPrice,
    decimal PurchasePrice,
    decimal GstRate,
    bool IsTaxable,
    string? HsnCode,
    string? Description,
    bool IsActive,
    Guid? CategoryId = null,
    IReadOnlyDictionary<string, string>? AttributeValues = null,
    IReadOnlyList<ProductVariantDto>? Variants = null,
    decimal? WholesalePrice = null,
    decimal? MinimumSellingPrice = null,
    bool IsSerialized = false,
    int? WarrantyMonths = null,
    bool RequiresSerialForWarranty = true,
    decimal? SavingsSpecialPrice = null);
