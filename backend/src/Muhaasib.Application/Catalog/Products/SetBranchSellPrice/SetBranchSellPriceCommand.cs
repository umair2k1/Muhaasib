using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Catalog.Products.SetBranchSellPrice;

public record SetBranchSellPriceCommand(
    Guid ProductId,
    Guid BranchId,
    decimal? SellPriceOverride) : IRequest, IRequiresPermission
{
    public string RequiredPermission => "inventory:manage";
}
