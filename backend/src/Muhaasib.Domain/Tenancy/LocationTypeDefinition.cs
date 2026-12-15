using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Tenancy;

/// <summary>
/// Configurable business location type (built-in or owner-defined) determining whether a location
/// holds inventory and/or maintains an independent shop cash balance and daily open/close register.
/// </summary>
public class LocationTypeDefinition
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string Code { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public bool MaintainsCashBalance { get; private set; }
    public bool HoldsInventory { get; private set; } = true;
    public bool IsBuiltIn { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; private set; }

    private LocationTypeDefinition() { }

    public static LocationTypeDefinition Create(
        Guid tenantId,
        string code,
        string name,
        bool maintainsCashBalance,
        bool holdsInventory = true,
        bool isBuiltIn = false,
        DateTimeOffset? createdAt = null)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("TenantId is required.", nameof(tenantId));

        var normalizedCode = LocationTypeCodes.Normalize(code);
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Location type name is required.", nameof(name));
        if (!holdsInventory && !maintainsCashBalance)
            throw new DomainValidationException("invalid_location_type", "A location type must either hold inventory or maintain a cash balance.");

        return new LocationTypeDefinition
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = normalizedCode,
            Name = name.Trim(),
            MaintainsCashBalance = maintainsCashBalance,
            HoldsInventory = holdsInventory,
            IsBuiltIn = isBuiltIn,
            IsActive = true,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow()
        };
    }

    public static LocationTypeDefinition Rehydrate(
        Guid id,
        Guid tenantId,
        string code,
        string name,
        bool maintainsCashBalance,
        bool holdsInventory,
        bool isBuiltIn,
        bool isActive,
        DateTimeOffset createdAt)
    {
        return new LocationTypeDefinition
        {
            Id = id,
            TenantId = tenantId,
            Code = code,
            Name = name,
            MaintainsCashBalance = maintainsCashBalance,
            HoldsInventory = holdsInventory,
            IsBuiltIn = isBuiltIn,
            IsActive = isActive,
            CreatedAt = createdAt
        };
    }

    public void Update(string name, bool maintainsCashBalance, bool holdsInventory, bool isActive)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Location type name is required.", nameof(name));
        if (!holdsInventory && !maintainsCashBalance)
            throw new DomainValidationException("invalid_location_type", "A location type must either hold inventory or maintain a cash balance.");

        if (IsBuiltIn && string.Equals(Code, LocationTypeCodes.Shop, StringComparison.OrdinalIgnoreCase))
        {
            if (!isActive)
                throw new DomainValidationException("builtin_location_type_immutable", "Built-in 'Shop' location type cannot be deactivated.");
            if (!maintainsCashBalance)
                throw new DomainValidationException("builtin_location_type_immutable", "Built-in 'Shop' location type must maintain a cash balance.");
        }
        else if (IsBuiltIn && maintainsCashBalance)
        {
            throw new DomainValidationException("builtin_location_type_immutable", "Built-in non-shop location types cannot maintain a cash balance.");
        }

        Name = name.Trim();
        MaintainsCashBalance = maintainsCashBalance;
        HoldsInventory = holdsInventory;
        IsActive = isActive;
    }
}
