using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Tenancy.Branches.CreateBranch;

public record CreateBranchCommand(
    string Code,
    string Name,
    string? Address,
    string? Phone,
    string? Email,
    string? Gstin,
    string? LocationType = null,
    Guid? LocationTypeId = null) : IRequest<Guid>, IHighImpactOperation, ISerializableRequest
{
    public string RequiredPermission => "branches:manage";
}
