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
    Guid? LocationTypeId = null) : IRequest<Guid>, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "branches:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "branches.create";
    public bool IdempotencyRequired => false;
}
