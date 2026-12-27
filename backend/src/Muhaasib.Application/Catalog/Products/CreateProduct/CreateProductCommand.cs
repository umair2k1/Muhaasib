using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Catalog.Products.CreateProduct;

public record CreateProductCommand(
    string Name,
    string? Category,
    decimal SellPrice,
    decimal PurchasePrice,
    decimal GstRate,
    string? HsnCode,
    string? Description = null,
    bool? IsTaxable = null,
    Guid? CategoryId = null,
    IReadOnlyDictionary<string, string?>? AttributeValues = null,
    IReadOnlyList<ProductVariantInput>? Variants = null,
    decimal? WholesalePrice = null,
    decimal? MinimumSellingPrice = null,
    bool IsSerialized = false,
    int? WarrantyMonths = null,
    bool RequiresSerialForWarranty = true,
    string? UnitOfMeasure = null,
    bool AllowDecimalQty = false,
    string? SecondaryUnitOfMeasure = null,
    decimal? SecondaryToBaseFactor = null,
    decimal? Mrp = null,
    decimal? ExchangePrice = null) : IRequest<Guid>, IRequiresPermission
{
    public string RequiredPermission => "inventory:manage";
}
