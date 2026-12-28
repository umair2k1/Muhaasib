using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Tenancy.LocationTypes.UpdateLocationType;

public record UpdateLocationTypeCommand(
    Guid Id,
    string Name,
    bool MaintainsCashBalance,
    bool HoldsInventory,
    bool IsActive = true)
    : IRequest, IHighImpactOperation, IRequiresOwner, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "branches:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "location_types.update";
    public bool IdempotencyRequired => false;
}
