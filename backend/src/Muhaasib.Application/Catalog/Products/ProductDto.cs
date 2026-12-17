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
    bool IsActive);

public record ProductVariantInput(
    string Sku,
    string Name,
    decimal SellPrice,
    decimal PurchasePrice,
    IReadOnlyDictionary<string, string?>? AttributeValues = null,
    bool IsDefault = false);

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
    IReadOnlyList<ProductVariantDto>? Variants = null);
