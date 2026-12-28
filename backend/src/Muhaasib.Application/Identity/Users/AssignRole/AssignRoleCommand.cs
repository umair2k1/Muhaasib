using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Identity.Users.AssignRole;

public record AssignRoleCommand(
    Guid UserId,
    Guid RoleId,
    Guid? BranchId = null) : IRequest, IHighImpactOperation, IIdempotentRequest
{
    public string RequiredPermission => "users:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"users.assign_role:{UserId}";
    public bool IdempotencyRequired => false;
}
