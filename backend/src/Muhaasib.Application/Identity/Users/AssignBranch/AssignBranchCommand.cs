using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Identity.Users.AssignBranch;

public record AssignBranchCommand(
    Guid UserId,
    Guid BranchId,
    bool IsDefault = false) : IRequest, IHighImpactOperation, IIdempotentRequest
{
    public string RequiredPermission => "users:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"users.assign_branch:{UserId}";
    public bool IdempotencyRequired => false;
}
