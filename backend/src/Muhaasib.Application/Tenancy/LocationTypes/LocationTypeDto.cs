namespace Muhaasib.Application.Tenancy.LocationTypes;

public record LocationTypeDto(
    Guid Id,
    string Code,
    string Name,
    bool MaintainsCashBalance,
    bool HoldsInventory,
    bool IsBuiltIn,
    bool IsActive);
