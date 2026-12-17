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
    bool? IsActive = null) : IRequest, IRequiresPermission
{
    public string RequiredPermission => "inventory:manage";
}
