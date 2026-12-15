namespace Muhaasib.Domain.Identity;

public class Role
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string Name { get; private set; } = default!;
    public bool IsOwner { get; private set; }

    private Role() { }

    public static Role Create(Guid tenantId, string name, bool? isOwner = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Role name required.", nameof(name));
        var trimmed = name.Trim();
        return new Role
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Name = trimmed,
            IsOwner = isOwner ?? string.Equals(trimmed, StandardRoles.Owner, StringComparison.OrdinalIgnoreCase)
        };
    }

    public static Role Rehydrate(Guid id, Guid tenantId, string name, bool isOwner = false)
    {
        return new Role
        {
            Id = id,
            TenantId = tenantId,
            Name = name,
            IsOwner = isOwner
        };
    }

    public void Rename(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Role name required.", nameof(name));
        Name = name.Trim();
    }
}
