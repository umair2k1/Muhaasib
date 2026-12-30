using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Devices;

internal enum DeviceDecisionAction
{
    Approve,
    Reject,
    Revoke
}

internal static class DeviceDecisionHelper
{
    public static async Task<(Device Entity, string ActorDeviceId)> LoadForActionAsync(
        IAppDbContext db,
        IAccessScope scope,
        IClientRequestContext clientContext,
        Guid deviceEntityId,
        uint? expectedRowVersion,
        CancellationToken ct)
    {
        if (clientContext.IsOfflineSync)
        {
            throw new DomainValidationException(
                "offline_approval_not_allowed",
                "Device enrollment and revocation decisions are online-only and cannot execute offline.");
        }

        if (string.IsNullOrWhiteSpace(clientContext.DeviceId))
        {
            throw new DomainValidationException(
                "device_id_required",
                "A non-empty X-Device-Id header is required for device management actions.");
        }

        var entity = await db.Set<Device>()
            .FirstOrDefaultAsync(d => d.Id == deviceEntityId && d.TenantId == scope.TenantId, ct);
        if (entity is null)
            throw new DomainValidationException("device_not_found", $"Device '{deviceEntityId}' was not found.");

        if (expectedRowVersion.HasValue && entity.RowVersion != expectedRowVersion.Value)
        {
            throw new DomainValidationException(
                "device_stale_state",
                "This device record was modified since you loaded it. Please reload and try again.");
        }

        return (entity, clientContext.DeviceId.Trim());
    }

    public static async Task RevokeDeviceRefreshTokensAsync(
        IAppDbContext db,
        Guid tenantId,
        string deviceId,
        CancellationToken ct)
    {
        var deviceTokens = await db.Set<RefreshToken>().IgnoreQueryFilters()
            .Join(
                db.Set<User>().IgnoreQueryFilters().Where(u => u.TenantId == tenantId),
                rt => rt.UserId,
                u => u.Id,
                (rt, _) => rt)
            .Where(rt => rt.DeviceId == deviceId && !rt.IsRevoked)
            .ToListAsync(ct);
        foreach (var token in deviceTokens)
        {
            token.Revoke();
        }
    }

    public static async Task SaveChangesWithConcurrencyGuardAsync(IAppDbContext db, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new DomainValidationException(
                "device_stale_state",
                "This device record was modified concurrently. Please reload and try again.");
        }
    }

    public static async Task<DeviceDto> DecideAsync(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IClientRequestContext clientContext,
        IAuditWriter audit,
        IMemoryCache cache,
        DeviceStatusCacheCoordinator? cacheCoordinator,
        TransactionPostCommitContext? postCommit,
        Guid deviceEntityId,
        DeviceDecisionAction action,
        string? friendlyName,
        string? reason,
        uint? expectedRowVersion,
        CancellationToken ct)
    {
        var (entity, actorDeviceId) = await LoadForActionAsync(
            db, scope, clientContext, deviceEntityId, expectedRowVersion, ct);

        var now = clock.UtcNow;

        switch (action)
        {
            case DeviceDecisionAction.Approve:
                entity.Approve(scope.UserId, actorDeviceId, now, friendlyName);
                break;
            case DeviceDecisionAction.Reject:
                entity.Reject(scope.UserId, actorDeviceId, now, reason);
                break;
            case DeviceDecisionAction.Revoke:
                entity.Revoke(scope.UserId, actorDeviceId, now, reason);
                // Immediately revoke all active refresh tokens bound to this device in this tenant.
                await RevokeDeviceRefreshTokensAsync(db, scope.TenantId, entity.DeviceId, ct);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, null);
        }

        DeviceStatusCacheCoordinator.InvalidateAfterCommit(
            postCommit, cacheCoordinator, cache, scope.TenantId, entity.DeviceId);

        var auditAction = action switch
        {
            DeviceDecisionAction.Approve => "device.approved",
            DeviceDecisionAction.Reject => "device.rejected",
            DeviceDecisionAction.Revoke => "device.revoked",
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null)
        };

        await audit.WriteAsync(
            branchId: null,
            action: auditAction,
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
                ActorDeviceId = actorDeviceId
            },
            ct: ct);

        await SaveChangesWithConcurrencyGuardAsync(db, ct);

        return await DeviceQueryHelper.MapOneAsync(db, entity, ct);
    }
}
