using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Identity.Roles.GetRoles;

public record GetRolesQuery : IRequest<IReadOnlyList<RoleDto>>, IRequiresPermission, IReadOnlyRequest
{
    public string RequiredPermission => "users:manage";
}
