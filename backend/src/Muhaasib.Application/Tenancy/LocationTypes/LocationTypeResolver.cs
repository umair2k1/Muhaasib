using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Tenancy.LocationTypes;

internal sealed record ResolvedLocationType(
    string Code,
    bool MaintainsCashBalance,
    bool HoldsInventory,
    Guid? LocationTypeId);

internal static class LocationTypeResolver
{
    public static async Task<ResolvedLocationType> ResolveAsync(
        IAppDbContext db,
        Guid tenantId,
        string? locationTypeCode,
        Guid? locationTypeId,
        CancellationToken ct)
    {
        if (locationTypeId.HasValue)
        {
            var byId = await db.Set<LocationTypeDefinition>()
                .FirstOrDefaultAsync(x => x.Id == locationTypeId.Value && x.TenantId == tenantId, ct);
            if (byId is null)
                throw new DomainValidationException("location_type_not_found", "The specified location type does not exist in this tenant.");
            if (!byId.IsActive)
                throw new DomainValidationException("invalid_location_type", $"Location type '{byId.Code}' is inactive.");

            return new ResolvedLocationType(byId.Code, byId.MaintainsCashBalance, byId.HoldsInventory, byId.Id);
        }

        string normalizedCode;
        try
        {
            normalizedCode = string.IsNullOrWhiteSpace(locationTypeCode)
                ? LocationTypeCodes.Shop
                : LocationTypeCodes.Normalize(locationTypeCode);
        }
        catch (ArgumentException ex)
        {
            throw new DomainValidationException("invalid_location_type", ex.Message);
        }

        var existing = await db.Set<LocationTypeDefinition>()
            .FirstOrDefaultAsync(x => x.TenantId == tenantId && x.Code.ToLower() == normalizedCode.ToLower(), ct);

        if (existing is not null)
        {
            if (!existing.IsActive)
                throw new DomainValidationException("invalid_location_type", $"Location type '{existing.Code}' is inactive.");

            return new ResolvedLocationType(existing.Code, existing.MaintainsCashBalance, existing.HoldsInventory, existing.Id);
        }

        // Fallback for built-in location types when a tenant was created without seeded LocationTypeDefinition rows (e.g., raw test setup).
        foreach (var (builtInCode, _, maintainsCash, holdsInventory) in LocationTypeCodes.BuiltInDefaults)
        {
            if (string.Equals(builtInCode, normalizedCode, StringComparison.OrdinalIgnoreCase))
                return new ResolvedLocationType(builtInCode, maintainsCash, holdsInventory, null);
        }

        throw new DomainValidationException("invalid_location_type",
            $"Location type '{normalizedCode}' is not configured. Create a custom location type first.");
    }
}
