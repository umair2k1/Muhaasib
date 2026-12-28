using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Tenancy.LocationTypes.CreateLocationType;

public record CreateLocationTypeCommand(
    string Code,
    string Name,
    bool MaintainsCashBalance = false,
    bool HoldsInventory = true)
    : IRequest<Guid>, IHighImpactOperation, IRequiresOwner, IIdempotentRequest
{
    public string RequiredPermission => "branches:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "location_types.create";
    public bool IdempotencyRequired => false;
}
