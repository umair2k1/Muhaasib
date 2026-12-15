using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Tenancy.Branches;

public record BranchDto(
    Guid Id,
    string Code,
    string Name,
    string? Address,
    string? Phone,
    string? Email,
    string? Gstin,
    bool IsActive,
    string LocationType = LocationTypeCodes.Shop,
    bool MaintainsCashBalance = true,
    bool HoldsInventory = true,
    Guid? LocationTypeId = null);
