using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Identity.Roles.UpdateRole;

public record UpdateRoleCommand(Guid RoleId, string Name, IReadOnlyList<string> PermissionCodes)
    : IRequest, IHighImpactOperation, IRequiresOwner, IOnlineOnlyOperation, IIdempotentRequest
{
    public string RequiredPermission => "users:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"roles.update:{RoleId}";
    public bool IdempotencyRequired => false;
}
