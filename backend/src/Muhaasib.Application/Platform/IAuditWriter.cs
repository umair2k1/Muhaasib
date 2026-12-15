namespace Muhaasib.Application.Platform;

public interface IAuditWriter
{
    Task WriteAsync(Guid? branchId, string action, string entityType, string entityId,
        object? changes, CancellationToken ct = default);

    Task WriteForActorAsync(Guid tenantId, Guid? branchId, Guid? userId, string? deviceId,
        string action, string entityType, string entityId, object? changes, CancellationToken ct = default)
        => WriteAsync(branchId, action, entityType, entityId, changes, ct);
}
