using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Identity.Users.SetDiscountLimit;

public record SetUserDiscountLimitCommand(
    Guid UserId,
    decimal? MaxDiscountPercent,
    decimal? MaxDiscountAmount) : IRequest, IHighImpactOperation, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.UsersManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"users.discount_limit:{UserId}";
    public bool IdempotencyRequired => false;
}
