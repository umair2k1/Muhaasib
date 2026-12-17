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
    decimal? MinimumSellingPrice = null) : IRequest<Guid>, IRequiresPermission
{
    public string RequiredPermission => "inventory:manage";
}
