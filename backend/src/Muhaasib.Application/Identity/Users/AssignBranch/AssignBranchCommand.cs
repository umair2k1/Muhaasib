using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Identity.Users.AssignBranch;

public record AssignBranchCommand(
    Guid UserId,
    Guid BranchId,
    bool IsDefault = false) : IRequest, IHighImpactOperation
{
    public string RequiredPermission => "users:manage";
}
