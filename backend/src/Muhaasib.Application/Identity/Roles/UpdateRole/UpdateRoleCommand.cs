using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Identity.Roles.UpdateRole;

public record UpdateRoleCommand(Guid RoleId, string Name, IReadOnlyList<string> PermissionCodes)
    : IRequest, IHighImpactOperation, IRequiresOwner, IOnlineOnlyOperation
{
    public string RequiredPermission => "users:manage";
}
