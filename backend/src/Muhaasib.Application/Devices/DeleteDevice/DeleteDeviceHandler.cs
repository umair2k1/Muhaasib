using MediatR;
using Microsoft.Extensions.Caching.Memory;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Devices;

namespace Muhaasib.Application.Devices.DeleteDevice;

public class DeleteDeviceHandler : IRequestHandler<DeleteDeviceCommand>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IClientRequestContext _clientContext;
    private readonly IAuditWriter _audit;
    private readonly IMemoryCache _cache;
    private readonly DeviceStatusCacheCoordinator? _cacheCoordinator;
    private readonly TransactionPostCommitContext? _postCommit;

    public DeleteDeviceHandler(
        IAppDbContext db,
        IAccessScope scope,
        IClientRequestContext clientContext,
        IAuditWriter audit,
        IMemoryCache cache,
        DeviceStatusCacheCoordinator? cacheCoordinator = null,
        TransactionPostCommitContext? postCommit = null)
    {
        _db = db;
        _scope = scope;
        _clientContext = clientContext;
        _audit = audit;
        _cache = cache;
        _cacheCoordinator = cacheCoordinator;
        _postCommit = postCommit;
    }

    public async Task Handle(DeleteDeviceCommand request, CancellationToken ct)
    {
        var (entity, actorDeviceId) = await DeviceDecisionHelper.LoadForActionAsync(
            _db, _scope, _clientContext, request.Id, request.ExpectedRowVersion, ct);

        entity.EnsureCanDelete(_scope.UserId, actorDeviceId);
        // Defensively revoke any stray unrevoked refresh tokens tied to this device ID.
        await DeviceDecisionHelper.RevokeDeviceRefreshTokensAsync(_db, _scope.TenantId, entity.DeviceId, ct);

        DeviceStatusCacheCoordinator.InvalidateAfterCommit(
            _postCommit, _cacheCoordinator, _cache, _scope.TenantId, entity.DeviceId);

        await _audit.WriteAsync(
            branchId: null,
            action: "device.deleted",
            entityType: "Device",
            entityId: entity.Id.ToString(),
            changes: new
            {
                entity.DeviceId,
                entity.FriendlyName,
                entity.Platform,
                entity.Status,
                entity.RequestedByUserId,
                entity.EnrolledAt,
                entity.ApprovedByUserId,
                entity.ApprovedAt,
                entity.RevokedByUserId,
                entity.RevokedAt,
                entity.RevocationReason,
                DeleteReason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim(),
                ActorDeviceId = actorDeviceId
            },
            ct: ct);

        _db.Set<Device>().Remove(entity);
        await DeviceDecisionHelper.SaveChangesWithConcurrencyGuardAsync(_db, ct);
    }
}
