using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Identity.Roles.CreateRole;

public record CreateRoleCommand(string Name, IReadOnlyList<string> PermissionCodes)
    : IRequest<Guid>, IHighImpactOperation, IIdempotentRequest
{
    public string RequiredPermission => "users:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "roles.create";
    public bool IdempotencyRequired => false;
}
