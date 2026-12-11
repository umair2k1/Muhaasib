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

    public AuditWriter(
        MuhaasibDbContext db,
        IAccessScope scope,
        ICorrelationContextAccessor correlation,
        IBusinessClock? clock = null)
    {
        _db = db;
        _scope = scope;
        _correlation = correlation;
        _clock = clock;
    }

    public async Task WriteAsync(Guid? branchId, string action, string entityType, string entityId,
        object? changes, CancellationToken ct = default)
    {
        var changesJson = changes is null ? null : JsonSerializer.Serialize(changes);
        var entry = AuditLogEntry.Create(_scope.TenantId, branchId, _correlation.CorrelationId,
            _scope.UserId, action, entityType, entityId, changesJson, _clock?.UtcNow);
        await _db.AuditLogEntries.AddAsync(entry, ct);
    }
}
