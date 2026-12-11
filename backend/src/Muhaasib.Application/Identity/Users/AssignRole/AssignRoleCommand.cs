using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Identity.Users.AssignRole;

public record AssignRoleCommand(
    Guid UserId,
    Guid RoleId,
    Guid? BranchId = null) : IRequest, IHighImpactOperation
{
    public string RequiredPermission => "users:manage";
}
