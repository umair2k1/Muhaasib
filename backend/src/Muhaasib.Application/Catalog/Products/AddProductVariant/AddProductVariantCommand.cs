using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Catalog.Products.AddProductVariant;

public record AddProductVariantCommand(
    Guid ProductId,
    string Sku,
    string Name,
    decimal SellPrice,
    decimal PurchasePrice,
    IReadOnlyDictionary<string, string?>? AttributeValues = null,
    bool IsDefault = false,
    decimal? WholesalePrice = null,
    decimal? MinimumSellingPrice = null,
    string? UnitOfMeasure = null,
    bool? AllowDecimalQty = null,
    string? SecondaryUnitOfMeasure = null,
    decimal? SecondaryToBaseFactor = null,
    decimal? Mrp = null,
    decimal? ExchangePrice = null) : IRequest<Guid>, IRequiresPermission
{
    public string RequiredPermission => "inventory:manage";
}
