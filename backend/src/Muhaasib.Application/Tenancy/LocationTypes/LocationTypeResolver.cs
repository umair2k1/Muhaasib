using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Tenancy.LocationTypes;

internal sealed record ResolvedLocationType(
    string Code,
    bool MaintainsCashBalance,
    bool HoldsInventory,
    Guid? LocationTypeId);

internal sealed record AuthoritativeBranchCapabilities(
    Branch Branch,
    bool MaintainsCashBalance,
    bool HoldsInventory);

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

    public static async Task<AuthoritativeBranchCapabilities> LoadAuthoritativeCapabilitiesAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid branchId,
        CancellationToken ct)
    {
        var branch = await db.Set<Branch>().AsNoTracking()
            .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Id == branchId, ct);
        if (branch is null)
            throw new DomainValidationException("branch_not_found", $"Location '{branchId}' was not found.");

        if (branch.LocationTypeId.HasValue)
        {
            var def = await db.Set<LocationTypeDefinition>().AsNoTracking()
                .FirstOrDefaultAsync(lt => lt.TenantId == tenantId && lt.Id == branch.LocationTypeId.Value, ct);
            if (def is not null)
            {
                return new AuthoritativeBranchCapabilities(branch, def.MaintainsCashBalance, def.HoldsInventory);
            }
        }

        return new AuthoritativeBranchCapabilities(branch, branch.MaintainsCashBalance, branch.HoldsInventory);
    }

    public static async Task<Branch> EnsurePosCheckoutAllowedAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid branchId,
        CancellationToken ct)
    {
        var caps = await LoadAuthoritativeCapabilitiesAsync(db, tenantId, branchId, ct);
        var branch = caps.Branch;
        if (!branch.IsActive)
            throw new DomainValidationException("branch_inactive", $"Location '{branch.Code}' is inactive.");
        if (!caps.MaintainsCashBalance)
            throw new DomainValidationException(
                "non_shop_location_not_allowed",
                $"Location '{branch.Name}' ({branch.LocationType}) does not support retail POS checkout.");
        if (!caps.HoldsInventory)
            throw new DomainValidationException(
                "non_inventory_location_not_allowed",
                $"Location '{branch.Name}' ({branch.LocationType}) does not hold stock for retail POS product checkout.");

        return branch;
    }

    public static async Task EnsureCanDisableHoldsInventoryAsync(
        IAppDbContext db,
        Guid tenantId,
        IReadOnlyCollection<Guid> branchIds,
        CancellationToken ct)
    {
        if (branchIds.Count == 0) return;

        var hasStock = await db.Set<BranchInventory>().AsNoTracking()
            .AnyAsync(bi => bi.TenantId == tenantId && branchIds.Contains(bi.BranchId) && bi.StockQty > 0, ct);
        if (hasStock)
        {
            throw new DomainValidationException(
                "location_holds_inventory_in_use",
                "Cannot disable inventory holding while one or more locations still hold stock.");
        }

        var hasPendingTransfers = await db.Set<InventoryTransfer>().AsNoTracking()
            .AnyAsync(t => t.TenantId == tenantId
                        && (t.Status == TransferStatus.Pending || t.Status == TransferStatus.PartiallyReceived)
                        && (branchIds.Contains(t.FromBranchId) || branchIds.Contains(t.ToBranchId)), ct);
        if (hasPendingTransfers)
        {
            throw new DomainValidationException(
                "location_holds_inventory_in_use",
                "Cannot disable inventory holding while pending stock transfers reference one or more affected locations.");
        }
    }

    public static async Task EnsureCanDeactivateBranchAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid branchId,
        CancellationToken ct)
    {
        var hasIncomingPendingTransfers = await db.Set<InventoryTransfer>().AsNoTracking()
            .AnyAsync(t => t.TenantId == tenantId
                        && (t.Status == TransferStatus.Pending || t.Status == TransferStatus.PartiallyReceived)
                        && t.ToBranchId == branchId, ct);
        if (hasIncomingPendingTransfers)
        {
            throw new DomainValidationException(
                "branch_pending_transfers",
                "Cannot deactivate this location while pending stock transfers are awaiting receipt at it.");
        }
    }

    public static async Task EnsureInventoryReturnLocationAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid branchId,
        CancellationToken ct)
    {
        var caps = await LoadAuthoritativeCapabilitiesAsync(db, tenantId, branchId, ct);
        if (!caps.Branch.IsActive)
            throw new DomainValidationException(
                "branch_inactive",
                $"Location '{caps.Branch.Code}' is inactive. Specify an active inventory-enabled return location.");
        if (!caps.HoldsInventory)
            throw new DomainValidationException(
                "non_inventory_location_not_allowed",
                $"Location '{caps.Branch.Name}' ({caps.Branch.LocationType}) is not configured to hold inventory. Specify an inventory-enabled return location.");
    }
}
