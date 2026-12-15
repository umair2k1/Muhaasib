namespace Muhaasib.Domain.Tenancy;

public class Branch
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string Code { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public string? Address { get; private set; }
    public string? Phone { get; private set; }
    public string? Email { get; private set; }
    public string? Gstin { get; private set; }
    public string LocationType { get; private set; } = LocationTypeCodes.Shop;
    public bool MaintainsCashBalance { get; private set; } = true;
    public bool HoldsInventory { get; private set; } = true;
    public Guid? LocationTypeId { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; private set; }

    private Branch() { }

    public static Branch Create(
        Guid tenantId,
        string code,
        string name,
        DateTimeOffset? createdAt = null,
        string locationType = LocationTypeCodes.Shop,
        bool? maintainsCashBalance = null,
        bool holdsInventory = true,
        Guid? locationTypeId = null)
    {
        code = (code ?? string.Empty).Trim().ToUpperInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(code, "^[A-Z1-9][A-Z0-9]{0,2}$"))
            throw new ArgumentException("Branch code must be 1-3 characters (A-Z, 0-9), not starting with 0.", nameof(code));
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Branch name is required.", nameof(name));

        var normalizedType = LocationTypeCodes.Normalize(locationType);
        var cashEnabled = maintainsCashBalance ?? LocationTypeCodes.DefaultMaintainsCashBalance(normalizedType);

        return new Branch
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = code,
            Name = name.Trim(),
            LocationType = normalizedType,
            MaintainsCashBalance = cashEnabled,
            HoldsInventory = holdsInventory,
            LocationTypeId = locationTypeId,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow()
        };
    }

    public static Branch Rehydrate(
        Guid id,
        Guid tenantId,
        string code,
        string name,
        string? address,
        string? phone,
        string? email,
        string? gstin,
        bool isActive,
        DateTimeOffset createdAt,
        string locationType = LocationTypeCodes.Shop,
        bool maintainsCashBalance = true,
        bool holdsInventory = true,
        Guid? locationTypeId = null)
    {
        return new Branch
        {
            Id = id,
            TenantId = tenantId,
            Code = code,
            Name = name,
            Address = address,
            Phone = phone,
            Email = email,
            Gstin = gstin,
            LocationType = string.IsNullOrWhiteSpace(locationType) ? LocationTypeCodes.Shop : locationType,
            MaintainsCashBalance = maintainsCashBalance,
            HoldsInventory = holdsInventory,
            LocationTypeId = locationTypeId,
            IsActive = isActive,
            CreatedAt = createdAt
        };
    }

    public void UpdateProfile(string name, string? address, string? phone, string? email, string? gstin)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Branch name is required.", nameof(name));
        Name = name.Trim();
        Address = address;
        Phone = phone;
        Email = email;
        Gstin = gstin;
    }

    public void UpdateLocationType(string locationType, bool maintainsCashBalance, bool holdsInventory, Guid? locationTypeId = null)
    {
        LocationType = LocationTypeCodes.Normalize(locationType);
        MaintainsCashBalance = maintainsCashBalance;
        HoldsInventory = holdsInventory;
        LocationTypeId = locationTypeId;
    }

    public void Deactivate() => IsActive = false;
    public void Activate() => IsActive = true;
}
