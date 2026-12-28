using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Tenancy.Branches.UpdateBranch;

public record UpdateBranchCommand(
    Guid Id,
    string Name,
    string? Address,
    string? Phone,
    string? Email,
    string? Gstin,
    bool IsActive,
    string? LocationType = null,
    Guid? LocationTypeId = null) : IRequest, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "branches:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "branches.update";
    public bool IdempotencyRequired => false;
}
