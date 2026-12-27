using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Catalog.Products.UpdateProductVariant;

public record UpdateProductVariantCommand(
    Guid ProductId,
    Guid VariantId,
    string? Sku = null,
    string? Name = null,
    decimal? SellPrice = null,
    decimal? PurchasePrice = null,
    IReadOnlyDictionary<string, string?>? AttributeValues = null,
    bool? IsDefault = null,
    bool? IsActive = null,
    decimal? WholesalePrice = null,
    decimal? MinimumSellingPrice = null,
    bool ClearWholesalePrice = false,
    bool ClearMinimumSellingPrice = false,
    string? UnitOfMeasure = null,
    bool? AllowDecimalQty = null,
    string? SecondaryUnitOfMeasure = null,
    decimal? SecondaryToBaseFactor = null,
    bool ClearUnitOfMeasureOverrides = false,
    bool ClearSecondaryUnit = false,
    decimal? Mrp = null,
    decimal? ExchangePrice = null,
    bool ClearMrp = false,
    bool ClearExchangePrice = false) : IRequest, IRequiresPermission
{
    public string RequiredPermission => "inventory:manage";
}
