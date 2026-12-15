using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Tenancy.LocationTypes.UpdateLocationType;

public record UpdateLocationTypeCommand(
    Guid Id,
    string Name,
    bool MaintainsCashBalance,
    bool HoldsInventory,
    bool IsActive = true)
    : IRequest, IHighImpactOperation, IRequiresOwner, ISerializableRequest
{
    public string RequiredPermission => "branches:manage";
}
