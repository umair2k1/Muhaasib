using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Tenancy.LocationTypes.CreateLocationType;

public record CreateLocationTypeCommand(
    string Code,
    string Name,
    bool MaintainsCashBalance = false,
    bool HoldsInventory = true)
    : IRequest<Guid>, IHighImpactOperation, IRequiresOwner
{
    public string RequiredPermission => "branches:manage";
}
