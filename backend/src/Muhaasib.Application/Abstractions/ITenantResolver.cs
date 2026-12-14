namespace Muhaasib.Application.Abstractions;

public record TenantPublicProfile(Guid TenantId, string Name, string Subdomain, bool IsActive);

public interface ITenantResolver
{
    /// <summary>
    /// Resolves the single active business configured for this deployment, or null if none is active.
    /// </summary>
    Task<TenantPublicProfile?> ResolveActiveBusinessAsync(CancellationToken ct = default);

    /// <summary>
    /// Resolves tenant from host like "apex.pos.muhaasib.io", "apex.localhost:4200"; null when no tenant matches.
    /// </summary>
    Task<TenantPublicProfile?> ResolveFromHostAsync(string host, CancellationToken ct = default);

    Task<TenantPublicProfile?> ResolveByIdAsync(Guid tenantId, CancellationToken ct = default);
}
