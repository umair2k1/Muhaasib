using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Identity.Users.DeactivateUser;

public record DeactivateUserCommand(Guid UserId) : IRequest, IHighImpactOperation, IIdempotentRequest
{
    public string RequiredPermission => "users:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"users.deactivate:{UserId}";
    public bool IdempotencyRequired => false;
}
