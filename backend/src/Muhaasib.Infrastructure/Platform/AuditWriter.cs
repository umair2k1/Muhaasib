using System.Text.Json;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Platform;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.Infrastructure.Platform;

public class AuditWriter : IAuditWriter
{
    private readonly MuhaasibDbContext _db;
    private readonly IAccessScope _scope;
    private readonly ICorrelationContextAccessor _correlation;
    private readonly IBusinessClock? _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public AuditWriter(
        MuhaasibDbContext db,
        IAccessScope scope,
        ICorrelationContextAccessor correlation,
        IBusinessClock? clock = null,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _correlation = correlation;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public Task WriteAsync(Guid? branchId, string action, string entityType, string entityId,
        object? changes, CancellationToken ct = default)
    {
        var userId = _scope.UserId == Guid.Empty ? (Guid?)null : _scope.UserId;
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        return WriteForActorAsync(_scope.TenantId, branchId, userId, deviceId, action, entityType, entityId, changes, ct);
    }

    public async Task WriteForActorAsync(Guid tenantId, Guid? branchId, Guid? userId, string? deviceId,
        string action, string entityType, string entityId, object? changes, CancellationToken ct = default)
    {
        var rawJson = changes is null ? null : JsonSerializer.Serialize(changes);
        var changesJson = rawJson is null ? null : LogRedactor.RedactJson(rawJson);
        var resolvedDeviceId = RequestAttribution.Normalize(deviceId) ?? RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var resolvedOperationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext);
        var entry = AuditLogEntry.Create(
            tenantId,
            branchId,
            _correlation.CorrelationId,
            userId,
            action,
            entityType,
            entityId,
            changesJson,
            _clock?.UtcNow,
            resolvedDeviceId,
            resolvedOperationId);
        await _db.AuditLogEntries.AddAsync(entry, ct);
    }
}
