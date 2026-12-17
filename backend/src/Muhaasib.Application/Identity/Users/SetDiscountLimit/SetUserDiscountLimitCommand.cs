using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Identity.Users.SetDiscountLimit;

public record SetUserDiscountLimitCommand(
    Guid UserId,
    decimal? MaxDiscountPercent,
    decimal? MaxDiscountAmount) : IRequest, IRequiresPermission, IHighImpactOperation
{
    public string RequiredPermission => PermissionCatalog.UsersManage;
}
