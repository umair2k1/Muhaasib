using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Catalog.Products.UpdateProduct;

public record UpdateProductCommand(
    Guid Id,
    string? Name = null,
    decimal? SellPrice = null,
    decimal? PurchasePrice = null,
    decimal? GstRate = null,
    bool? IsMarginScheme = null,
    string? Description = null,
    bool? IsActive = null) : IRequest, IRequiresPermission
{
    public string RequiredPermission => "inventory:manage";
}
