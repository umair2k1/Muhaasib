using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Identity;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Platform;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Devices;

/// <summary>
/// Shared credential verification, device-ID resolution, and bootstrap/pending enrollment logic
/// reused by both LoginHandler and EnrollDeviceHandler.
/// </summary>
internal static class DeviceEnrollmentHelper
{
    private static string? _dummyPasswordHash;

    public static string ResolveDeviceId(string? explicitDeviceId, IClientRequestContext? clientContext)
    {
        var bodyId = string.IsNullOrWhiteSpace(explicitDeviceId) ? null : Device.NormalizeDeviceId(explicitDeviceId);
        var headerId = string.IsNullOrWhiteSpace(clientContext?.DeviceId) ? null : Device.NormalizeDeviceId(clientContext.DeviceId);

        if (bodyId is not null && headerId is not null && !string.Equals(bodyId, headerId, StringComparison.Ordinal))
        {
            throw new DomainValidationException(
                "device_mismatch",
                "Device identifier in request body does not match X-Device-Id header.");
        }

        return bodyId ?? headerId ?? throw new DomainValidationException(
            "device_id_required",
            "A non-empty X-Device-Id header or deviceId is required.");
    }

    public static async Task<(User User, LoadedUserAccess Access)> AuthenticateAsync(
        IAppDbContext db,
        IPasswordHasher hasher,
        Guid tenantId,
        string email,
        string password,
        CancellationToken ct)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var user = await db.Set<User>().IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.TenantId == tenantId && u.Email == normalizedEmail, ct);

        if (user is null || !user.IsActive)
        {
            var dummyHash = Volatile.Read(ref _dummyPasswordHash);
            if (dummyHash is null)
            {
                dummyHash = hasher.Hash("muhaasib-timing-equalizer-placeholder-not-a-secret");
                Volatile.Write(ref _dummyPasswordHash, dummyHash);
            }
            _ = hasher.Verify(password, dummyHash);
            throw new DomainException("invalid_credentials", "Invalid email or password.");
        }

        if (!hasher.Verify(password, user.PasswordHash))
            throw new DomainException("invalid_credentials", "Invalid email or password.");

        var tenant = await db.Set<Tenant>().IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == tenantId, ct);
        if (tenant is null || !tenant.IsActive)
            throw new DomainException("tenant_inactive", "This tenant account is not active.");

        var access = await UserAccessLoader.LoadAsync(db, user.Id, user.TenantId, ct);
        return (user, access);
    }

    public static async Task<(Device Device, bool Mutated)> EnsureEnrolledOrBootstrapAsync(
        IAppDbContext db,
        User user,
        LoadedUserAccess access,
        string deviceId,
        string? friendlyName,
        string? platform,
        DateTimeOffset now,
        string? correlationId,
        bool allowReRequestRejected,
        CancellationToken ct,
        IMemoryCache? cache = null,
        DeviceStatusCacheCoordinator? deviceCoordinator = null,
        TransactionPostCommitContext? postCommit = null,
        string? operationId = null)
    {
        var existing = await db.Set<Device>().IgnoreQueryFilters()
            .FirstOrDefaultAsync(d => d.TenantId == user.TenantId && d.DeviceId == deviceId, ct);

        if (existing is not null)
        {
            if (existing.Status == DeviceStatus.Pending && access.IsOwner)
            {
                var anyApproved = await db.Set<Device>().IgnoreQueryFilters()
                    .AnyAsync(d => d.TenantId == user.TenantId && d.Status == DeviceStatus.Approved, ct);
                if (!anyApproved)
                {
                    existing.BootstrapApprove(user.Id, now, friendlyName, platform);
                    if (cache is not null)
                    {
                        DeviceStatusCacheCoordinator.InvalidateAfterCommit(
                            postCommit, deviceCoordinator, cache, user.TenantId, existing.DeviceId);
                    }
                    await db.Set<AuditLogEntry>().AddAsync(AuditLogEntry.Create(
                        user.TenantId,
                        branchId: null,
                        correlationId,
                        user.Id,
                        action: "device.enrolled.bootstrap",
                        entityType: "Device",
                        entityId: existing.Id.ToString(),
                        changesJson: JsonSerializer.Serialize(new
                        {
                            existing.DeviceId,
                            existing.FriendlyName,
                            existing.Platform,
                            existing.Status,
                            existing.RequestedByUserId,
                            ApprovedByUserId = user.Id,
                            ApprovedAt = now,
                            Bootstrap = true
                        }),
                        occurredAt: now,
                        deviceId: existing.DeviceId,
                        operationId: operationId), ct);
                    return (existing, true);
                }
            }

            if (allowReRequestRejected && existing.Status is DeviceStatus.Pending or DeviceStatus.Rejected)
            {
                var wasRejected = existing.Status == DeviceStatus.Rejected;
                existing.UpdateEnrollmentDetails(friendlyName, platform, user.Id, now);
                await db.Set<AuditLogEntry>().AddAsync(AuditLogEntry.Create(
                    user.TenantId,
                    branchId: null,
                    correlationId,
                    user.Id,
                    action: wasRejected ? "device.enrollment.re_requested" : "device.enrollment.updated",
                    entityType: "Device",
                    entityId: existing.Id.ToString(),
                    changesJson: JsonSerializer.Serialize(new
                    {
                        existing.DeviceId,
                        existing.FriendlyName,
                        existing.Platform,
                        existing.Status,
                        RequestedByUserId = user.Id,
                        RequestedAt = now
                    }),
                    occurredAt: now,
                    deviceId: existing.DeviceId,
                    operationId: operationId), ct);
                return (existing, true);
            }

            return (existing, false);
        }

        var hasApprovedDevice = await db.Set<Device>().IgnoreQueryFilters()
            .AnyAsync(d => d.TenantId == user.TenantId && d.Status == DeviceStatus.Approved, ct);

        if (!hasApprovedDevice && access.IsOwner)
        {
            var bootstrap = Device.CreateApprovedBootstrap(
                user.TenantId, deviceId, friendlyName, platform, user.Id, now);
            await db.Set<Device>().AddAsync(bootstrap, ct);
            if (cache is not null)
            {
                DeviceStatusCacheCoordinator.InvalidateAfterCommit(
                    postCommit, deviceCoordinator, cache, user.TenantId, bootstrap.DeviceId);
            }
            await db.Set<AuditLogEntry>().AddAsync(AuditLogEntry.Create(
                user.TenantId,
                branchId: null,
                correlationId,
                user.Id,
                action: "device.enrolled.bootstrap",
                entityType: "Device",
                entityId: bootstrap.Id.ToString(),
                changesJson: JsonSerializer.Serialize(new
                {
                    bootstrap.DeviceId,
                    bootstrap.FriendlyName,
                    bootstrap.Platform,
                    bootstrap.Status,
                    RequestedByUserId = user.Id,
                    ApprovedByUserId = user.Id,
                    ApprovedAt = now,
                    Bootstrap = true
                }),
                occurredAt: now,
                deviceId: bootstrap.DeviceId,
                operationId: operationId), ct);
            return (bootstrap, true);
        }

        var pending = Device.RequestEnrollment(
            user.TenantId, deviceId, friendlyName, platform, user.Id, now);
        await db.Set<Device>().AddAsync(pending, ct);
        await db.Set<AuditLogEntry>().AddAsync(AuditLogEntry.Create(
            user.TenantId,
            branchId: null,
            correlationId,
            user.Id,
            action: "device.enrollment.requested",
            entityType: "Device",
            entityId: pending.Id.ToString(),
            changesJson: JsonSerializer.Serialize(new
            {
                pending.DeviceId,
                pending.FriendlyName,
                pending.Platform,
                pending.Status,
                RequestedByUserId = user.Id,
                RequestedAt = now
            }),
            occurredAt: now,
            deviceId: pending.DeviceId,
            operationId: operationId), ct);
        return (pending, true);
    }
}
