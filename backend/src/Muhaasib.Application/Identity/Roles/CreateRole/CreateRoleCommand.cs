using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Identity.Roles.CreateRole;

public record CreateRoleCommand(string Name, IReadOnlyList<string> PermissionCodes)
    : IRequest<Guid>, IHighImpactOperation
{
    public string RequiredPermission => "users:manage";
}
