using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Devices;

/// <summary>
/// Enrolled or pending client device authorized to access a tenant's API (req §18.2).
/// Enforces owner-approval before access and immediate owner revocation from another authorized device.
/// </summary>
public class Device
{
    public const int MaxDeviceIdLength = 128;
    public const int MaxFriendlyNameLength = 120;
    public const int MaxPlatformLength = 32;
    public const int MaxReasonLength = 500;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string DeviceId { get; private set; } = default!;
    public string FriendlyName { get; private set; } = default!;
    public string Platform { get; private set; } = default!;
    public string Status { get; private set; } = DeviceStatus.Pending;
    public Guid RequestedByUserId { get; private set; }
    public DateTimeOffset EnrolledAt { get; private set; }
    public Guid? ApprovedByUserId { get; private set; }
    public DateTimeOffset? ApprovedAt { get; private set; }
    public Guid? RevokedByUserId { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public string? RevocationReason { get; private set; }
    public uint RowVersion { get; private set; }

    private Device() { }

    public static Device RequestEnrollment(
        Guid tenantId,
        string? deviceId,
        string? friendlyName,
        string? platform,
        Guid requestedByUserId,
        DateTimeOffset enrolledAt)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (requestedByUserId == Guid.Empty)
            throw new ArgumentException("RequestedByUserId is required.", nameof(requestedByUserId));

        var normalizedDeviceId = NormalizeDeviceId(deviceId);
        var normalizedPlatform = DevicePlatform.Normalize(platform, normalizedDeviceId);
        var normalizedName = NormalizeFriendlyName(friendlyName, normalizedDeviceId, normalizedPlatform);

        return new Device
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            DeviceId = normalizedDeviceId,
            FriendlyName = normalizedName,
            Platform = normalizedPlatform,
            Status = DeviceStatus.Pending,
            RequestedByUserId = requestedByUserId,
            EnrolledAt = enrolledAt
        };
    }

    public static Device CreateApprovedBootstrap(
        Guid tenantId,
        string? deviceId,
        string? friendlyName,
        string? platform,
        Guid ownerUserId,
        DateTimeOffset enrolledAt)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (ownerUserId == Guid.Empty)
            throw new ArgumentException("OwnerUserId is required.", nameof(ownerUserId));

        var normalizedDeviceId = NormalizeDeviceId(deviceId);
        var normalizedPlatform = DevicePlatform.Normalize(platform, normalizedDeviceId);
        var normalizedName = NormalizeFriendlyName(friendlyName, normalizedDeviceId, normalizedPlatform);

        return new Device
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            DeviceId = normalizedDeviceId,
            FriendlyName = normalizedName,
            Platform = normalizedPlatform,
            Status = DeviceStatus.Approved,
            RequestedByUserId = ownerUserId,
            EnrolledAt = enrolledAt,
            ApprovedByUserId = ownerUserId,
            ApprovedAt = enrolledAt
        };
    }

    public static Device Rehydrate(
        Guid id,
        Guid tenantId,
        string deviceId,
        string friendlyName,
        string platform,
        string status,
        Guid requestedByUserId,
        DateTimeOffset enrolledAt,
        Guid? approvedByUserId,
        DateTimeOffset? approvedAt,
        Guid? revokedByUserId,
        DateTimeOffset? revokedAt,
        string? revocationReason)
    {
        if (!DeviceStatus.TryNormalize(status, out var canonicalStatus))
            throw new DomainValidationException("invalid_device_record", $"Invalid device status '{status}'.");

        if (canonicalStatus == DeviceStatus.Pending)
        {
            if (approvedByUserId.HasValue || approvedAt.HasValue || revokedByUserId.HasValue || revokedAt.HasValue)
                throw new DomainValidationException("invalid_device_record", "Pending devices cannot retain approval or revocation evidence.");
        }
        else if (canonicalStatus == DeviceStatus.Approved)
        {
            if (!approvedByUserId.HasValue || approvedByUserId.Value == Guid.Empty || !approvedAt.HasValue
                || revokedByUserId.HasValue || revokedAt.HasValue)
            {
                throw new DomainValidationException("invalid_device_record", "Approved devices must retain approver and timestamp without revocation evidence.");
            }
        }
        else if (canonicalStatus is DeviceStatus.Rejected or DeviceStatus.Revoked)
        {
            if (!revokedByUserId.HasValue || revokedByUserId.Value == Guid.Empty || !revokedAt.HasValue)
                throw new DomainValidationException("invalid_device_record", $"'{canonicalStatus}' devices must retain actor and timestamp.");
        }

        return new Device
        {
            Id = id,
            TenantId = tenantId,
            DeviceId = NormalizeDeviceId(deviceId),
            FriendlyName = NormalizeFriendlyName(friendlyName, deviceId, platform),
            Platform = DevicePlatform.Normalize(platform, deviceId),
            Status = canonicalStatus,
            RequestedByUserId = requestedByUserId,
            EnrolledAt = enrolledAt,
            ApprovedByUserId = approvedByUserId,
            ApprovedAt = approvedAt,
            RevokedByUserId = revokedByUserId,
            RevokedAt = revokedAt,
            RevocationReason = NormalizeReason(revocationReason)
        };
    }

    public void UpdateEnrollmentDetails(string? friendlyName, string? platform, Guid actorUserId, DateTimeOffset now)
    {
        if (Status == DeviceStatus.Revoked)
            throw new DomainValidationException("device_revoked", "A revoked device cannot be re-enrolled with the same device identifier.");
        if (Status == DeviceStatus.Approved)
            return;

        var normalizedPlatform = DevicePlatform.Normalize(platform, DeviceId);
        var normalizedName = NormalizeFriendlyName(friendlyName, DeviceId, normalizedPlatform);

        FriendlyName = normalizedName;
        Platform = normalizedPlatform;

        if (Status == DeviceStatus.Rejected)
        {
            if (actorUserId == Guid.Empty)
                throw new ArgumentException("ActorUserId is required.", nameof(actorUserId));

            Status = DeviceStatus.Pending;
            RequestedByUserId = actorUserId;
            EnrolledAt = now;
            ApprovedByUserId = null;
            ApprovedAt = null;
            RevokedByUserId = null;
            RevokedAt = null;
            RevocationReason = null;
        }
    }

    public void Approve(Guid approverUserId, string? approverDeviceId, DateTimeOffset approvedAt, string? friendlyName = null)
    {
        EnsureCanDecidePending(approverUserId, approverDeviceId);
        if (!string.IsNullOrWhiteSpace(friendlyName))
        {
            FriendlyName = NormalizeFriendlyName(friendlyName, DeviceId, Platform);
        }

        Status = DeviceStatus.Approved;
        ApprovedByUserId = approverUserId;
        ApprovedAt = approvedAt;
    }

    /// <summary>
    /// Upgrades an existing Pending device during first-owner tenant bootstrap when no Approved device exists.
    /// </summary>
    public void BootstrapApprove(Guid ownerUserId, DateTimeOffset approvedAt, string? friendlyName = null, string? platform = null)
    {
        if (ownerUserId == Guid.Empty)
            throw new ArgumentException("OwnerUserId is required.", nameof(ownerUserId));
        if (Status != DeviceStatus.Pending)
            throw new DomainValidationException("device_not_pending", $"Device is already '{Status}'.");

        if (!string.IsNullOrWhiteSpace(platform))
        {
            Platform = DevicePlatform.Normalize(platform, DeviceId);
        }
        if (!string.IsNullOrWhiteSpace(friendlyName))
        {
            FriendlyName = NormalizeFriendlyName(friendlyName, DeviceId, Platform);
        }

        Status = DeviceStatus.Approved;
        ApprovedByUserId = ownerUserId;
        ApprovedAt = approvedAt;
    }

    public void Reject(Guid actorUserId, string? actorDeviceId, DateTimeOffset rejectedAt, string? reason = null)
    {
        EnsureCanDecidePending(actorUserId, actorDeviceId);
        Status = DeviceStatus.Rejected;
        RevokedByUserId = actorUserId;
        RevokedAt = rejectedAt;
        RevocationReason = NormalizeReason(reason);
    }

    public void Revoke(Guid actorUserId, string? actorDeviceId, DateTimeOffset revokedAt, string? reason = null)
    {
        if (actorUserId == Guid.Empty)
            throw new ArgumentException("ActorUserId is required.", nameof(actorUserId));
        if (string.IsNullOrWhiteSpace(actorDeviceId))
            throw new DomainValidationException("device_id_required", "A non-empty device identifier is required to revoke a device.");
        if (Status == DeviceStatus.Revoked)
            throw new DomainValidationException("device_already_revoked", "This device is already revoked.");
        if (Status == DeviceStatus.Rejected)
            throw new DomainValidationException("device_not_revocable", "A rejected device cannot be revoked.");
        if (string.Equals(actorDeviceId.Trim(), DeviceId, StringComparison.Ordinal))
            throw new DomainValidationException("cannot_revoke_current_device", "Cannot revoke the device currently making this request. Revoke from another authorized device.");

        Status = DeviceStatus.Revoked;
        RevokedByUserId = actorUserId;
        RevokedAt = revokedAt;
        RevocationReason = NormalizeReason(reason);
    }

    public void EnsureCanDelete(Guid actorUserId, string? actorDeviceId)
    {
        if (actorUserId == Guid.Empty)
            throw new ArgumentException("ActorUserId is required.", nameof(actorUserId));
        if (string.IsNullOrWhiteSpace(actorDeviceId))
            throw new DomainValidationException("device_id_required", "A non-empty device identifier is required to delete a device.");
        if (string.Equals(actorDeviceId.Trim(), DeviceId, StringComparison.Ordinal))
            throw new DomainValidationException("cannot_delete_current_device", "Cannot delete the device currently making this request.");
        if (Status == DeviceStatus.Approved)
            throw new DomainValidationException("cannot_delete_approved_device", "Approved devices must be revoked before they can be deleted.");
    }

    private void EnsureCanDecidePending(Guid actorUserId, string? actorDeviceId)
    {
        if (actorUserId == Guid.Empty)
            throw new ArgumentException("ActorUserId is required.", nameof(actorUserId));
        if (string.IsNullOrWhiteSpace(actorDeviceId))
            throw new DomainValidationException("device_id_required", "A non-empty device identifier is required to decide device enrollment.");
        if (Status != DeviceStatus.Pending)
            throw new DomainValidationException("device_not_pending", $"Device is already '{Status}'.");
        if (string.Equals(actorDeviceId.Trim(), DeviceId, StringComparison.Ordinal))
            throw new DomainValidationException("self_device_approval_not_allowed", "An unapproved device cannot approve or reject itself.");
    }

    public static string NormalizeDeviceId(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            throw new DomainValidationException("device_id_required", "A non-empty device identifier is required.");

        var trimmed = deviceId.Trim();
        return trimmed.Length <= MaxDeviceIdLength ? trimmed : trimmed[..MaxDeviceIdLength];
    }

    private static string NormalizeFriendlyName(string? friendlyName, string deviceId, string platform)
    {
        if (!string.IsNullOrWhiteSpace(friendlyName))
        {
            var trimmed = friendlyName.Trim();
            return trimmed.Length <= MaxFriendlyNameLength ? trimmed : trimmed[..MaxFriendlyNameLength];
        }

        var shortId = deviceId.Length <= 16 ? deviceId : deviceId[^12..];
        var fallback = $"{platform} ({shortId})";
        return fallback.Length <= MaxFriendlyNameLength ? fallback : fallback[..MaxFriendlyNameLength];
    }

    private static string? NormalizeReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return null;

        var trimmed = reason.Trim();
        return trimmed.Length <= MaxReasonLength ? trimmed : trimmed[..MaxReasonLength];
    }
}
