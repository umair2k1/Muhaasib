using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Catalog.Products.UpdateProduct;

public record UpdateProductCommand(
    Guid Id,
    string? Name = null,
    decimal? SellPrice = null,
    decimal? PurchasePrice = null,
    decimal? GstRate = null,
    string? Description = null,
    bool? IsActive = null,
    string? Category = null,
    string? HsnCode = null,
    bool? IsTaxable = null,
    Guid? CategoryId = null,
    IReadOnlyDictionary<string, string?>? AttributeValues = null,
    decimal? WholesalePrice = null,
    decimal? MinimumSellingPrice = null,
    bool ClearWholesalePrice = false,
    bool ClearMinimumSellingPrice = false,
    bool? IsSerialized = null,
    int? WarrantyMonths = null,
    bool ClearWarrantyMonths = false,
    bool? RequiresSerialForWarranty = null,
    string? UnitOfMeasure = null,
    bool? AllowDecimalQty = null,
    string? SecondaryUnitOfMeasure = null,
    decimal? SecondaryToBaseFactor = null,
    bool ClearSecondaryUnit = false,
    bool ClearCategory = false,
    decimal? Mrp = null,
    decimal? ExchangePrice = null,
    bool ClearMrp = false,
    bool ClearExchangePrice = false) : IRequest, IRequiresPermission
{
    public string RequiredPermission => "inventory:manage";
}
