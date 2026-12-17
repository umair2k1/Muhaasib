using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Approvals;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Catalog.Products.SuggestVariantPrice;

public record SuggestVariantPriceCommand(
    Guid ProductId,
    Guid VariantId,
    decimal? SellPrice = null,
    decimal? WholesalePrice = null,
    decimal? MinimumSellingPrice = null,
    string? Reason = null) : IRequest<ApprovalRequestDto>, IRequiresPermission, IOnlineOnlyOperation
{
    public string RequiredPermission => PermissionCatalog.PosCheckout;
}
