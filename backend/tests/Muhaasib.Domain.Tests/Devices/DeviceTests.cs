using FluentAssertions;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Tests.Devices;

public class DeviceTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void RequestEnrollment_SetsPendingStateAndInfersPlatformAndFriendlyName()
    {
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var device = Device.RequestEnrollment(
            tenantId,
            "  android-pos-counter-1  ",
            null,
            null,
            userId,
            BaseTime);

        device.Id.Should().NotBeEmpty();
        device.TenantId.Should().Be(tenantId);
        device.DeviceId.Should().Be("android-pos-counter-1");
        device.Platform.Should().Be(DevicePlatform.Android);
        device.FriendlyName.Should().StartWith("Android (");
        device.Status.Should().Be(DeviceStatus.Pending);
        device.RequestedByUserId.Should().Be(userId);
        device.EnrolledAt.Should().Be(BaseTime);
        device.ApprovedByUserId.Should().BeNull();
        device.RevokedByUserId.Should().BeNull();
    }

    [Fact]
    public void CreateApprovedBootstrap_SetsApprovedStateAndAuditActor()
    {
        var tenantId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();

        var device = Device.CreateApprovedBootstrap(
            tenantId,
            "web-owner-browser",
            "Owner Office Chrome",
            "web",
            ownerId,
            BaseTime);

        device.Status.Should().Be(DeviceStatus.Approved);
        device.Platform.Should().Be(DevicePlatform.Web);
        device.FriendlyName.Should().Be("Owner Office Chrome");
        device.RequestedByUserId.Should().Be(ownerId);
        device.ApprovedByUserId.Should().Be(ownerId);
        device.ApprovedAt.Should().Be(BaseTime);
        device.RevokedByUserId.Should().BeNull();
    }

    [Fact]
    public void Approve_FromAnotherDevice_TransitionsToApprovedAndPreventsSecondDecision()
    {
        var requesterId = Guid.NewGuid();
        var approverId = Guid.NewGuid();
        var device = Device.RequestEnrollment(
            Guid.NewGuid(),
            "android-pos-02",
            "Counter 2",
            DevicePlatform.Android,
            requesterId,
            BaseTime);

        var approvedAt = BaseTime.AddMinutes(5);
        device.Approve(approverId, "web-owner-01", approvedAt, "Main Counter Tablet");

        device.Status.Should().Be(DeviceStatus.Approved);
        device.FriendlyName.Should().Be("Main Counter Tablet");
        device.ApprovedByUserId.Should().Be(approverId);
        device.ApprovedAt.Should().Be(approvedAt);

        var secondDecision = () => device.Reject(approverId, "web-owner-01", approvedAt.AddMinutes(1), "Too late");
        secondDecision.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "device_not_pending");
    }

    [Fact]
    public void SelfDeviceApprovalOrRejection_ThrowsSelfDeviceApprovalNotAllowed()
    {
        var userId = Guid.NewGuid();
        var device = Device.RequestEnrollment(
            Guid.NewGuid(),
            "web-new-device",
            "New Browser",
            DevicePlatform.Web,
            userId,
            BaseTime);

        var selfApprove = () => device.Approve(userId, "web-new-device", BaseTime.AddMinutes(1));
        selfApprove.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "self_device_approval_not_allowed");

        var selfReject = () => device.Reject(userId, "web-new-device", BaseTime.AddMinutes(1), "Self");
        selfReject.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "self_device_approval_not_allowed");

        device.Status.Should().Be(DeviceStatus.Pending);
    }

    [Fact]
    public void Revoke_CannotRevokeCurrentDevice_AndRequiresNonRejectedState()
    {
        var ownerId = Guid.NewGuid();
        var device = Device.CreateApprovedBootstrap(
            Guid.NewGuid(),
            "web-owner-01",
            "Owner Laptop",
            DevicePlatform.Web,
            ownerId,
            BaseTime);

        var selfRevoke = () => device.Revoke(ownerId, "web-owner-01", BaseTime.AddMinutes(2), "Accidental");
        selfRevoke.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "cannot_revoke_current_device");

        device.Revoke(ownerId, "web-owner-02", BaseTime.AddMinutes(3), "Laptop stolen");
        device.Status.Should().Be(DeviceStatus.Revoked);
        device.RevokedByUserId.Should().Be(ownerId);
        device.RevokedAt.Should().Be(BaseTime.AddMinutes(3));
        device.RevocationReason.Should().Be("Laptop stolen");

        var secondRevoke = () => device.Revoke(ownerId, "web-owner-02", BaseTime.AddMinutes(4));
        secondRevoke.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "device_already_revoked");

        var reEnroll = () => device.UpdateEnrollmentDetails("Renamed", DevicePlatform.Web, ownerId, BaseTime.AddMinutes(5));
        reEnroll.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "device_revoked");
    }

    [Fact]
    public void Reject_ThenUpdateEnrollmentDetails_ReOpensPendingRequestAndClearsRejectionMetadata()
    {
        var requesterId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var device = Device.RequestEnrollment(
            Guid.NewGuid(),
            "android-pos-03",
            "Unknown Tablet",
            DevicePlatform.Android,
            requesterId,
            BaseTime);

        device.Reject(ownerId, "web-owner-01", BaseTime.AddMinutes(1), "Unrecognized name");
        device.Status.Should().Be(DeviceStatus.Rejected);

        var revokeRejected = () => device.Revoke(ownerId, "web-owner-01", BaseTime.AddMinutes(2));
        revokeRejected.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "device_not_revocable");

        var retryAt = BaseTime.AddMinutes(10);
        device.UpdateEnrollmentDetails("Shop 2 Counter", DevicePlatform.Android, requesterId, retryAt);

        device.Status.Should().Be(DeviceStatus.Pending);
        device.FriendlyName.Should().Be("Shop 2 Counter");
        device.EnrolledAt.Should().Be(retryAt);
        device.RevokedByUserId.Should().BeNull();
        device.RevokedAt.Should().BeNull();
        device.RevocationReason.Should().BeNull();
    }

    [Fact]
    public void Rehydrate_InvalidEvidenceOrStatus_ThrowsInvalidDeviceRecord()
    {
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var invalidStatus = () => Device.Rehydrate(
            Guid.NewGuid(), tenantId, "web-1", "Web", DevicePlatform.Web, "Unknown",
            userId, BaseTime, null, null, null, null, null);
        invalidStatus.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_device_record");

        var pendingWithApprover = () => Device.Rehydrate(
            Guid.NewGuid(), tenantId, "web-1", "Web", DevicePlatform.Web, DeviceStatus.Pending,
            userId, BaseTime, userId, BaseTime, null, null, null);
        pendingWithApprover.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_device_record");

        var approvedWithoutApprover = () => Device.Rehydrate(
            Guid.NewGuid(), tenantId, "web-1", "Web", DevicePlatform.Web, DeviceStatus.Approved,
            userId, BaseTime, null, null, null, null, null);
        approvedWithoutApprover.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_device_record");

        var revokedWithoutActor = () => Device.Rehydrate(
            Guid.NewGuid(), tenantId, "web-1", "Web", DevicePlatform.Web, DeviceStatus.Revoked,
            userId, BaseTime, userId, BaseTime, null, null, "Lost");
        revokedWithoutActor.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_device_record");

        var validLowercase = Device.Rehydrate(
            Guid.NewGuid(), tenantId, "web-1", "Web", DevicePlatform.Web, "approved",
            userId, BaseTime, userId, BaseTime, null, null, null);
        validLowercase.Status.Should().Be(DeviceStatus.Approved);
    }

    [Theory]
    [InlineData(null, "web-abc", "Web")]
    [InlineData(null, "android-123", "Android")]
    [InlineData(null, "desktop-win", "Desktop")]
    [InlineData(null, "custom-xyz", "Other")]
    [InlineData("ANDROID", "custom-xyz", "Android")]
    public void DevicePlatformNormalize_ResolvesExpectedPlatform(string? input, string deviceId, string expected)
    {
        DevicePlatform.Normalize(input, deviceId).Should().Be(expected);
    }

    [Fact]
    public void BootstrapApprove_UpgradesPendingDevice_AndRejectsNonPending()
    {
        var requesterId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var pending = Device.RequestEnrollment(
            Guid.NewGuid(), "web-shared-1", "Shared Browser", null, requesterId, BaseTime);

        pending.BootstrapApprove(ownerId, BaseTime.AddMinutes(1), "Owner Shared Browser", DevicePlatform.Web);

        pending.Status.Should().Be(DeviceStatus.Approved);
        pending.FriendlyName.Should().Be("Owner Shared Browser");
        pending.ApprovedByUserId.Should().Be(ownerId);
        pending.ApprovedAt.Should().Be(BaseTime.AddMinutes(1));

        var repeat = () => pending.BootstrapApprove(ownerId, BaseTime.AddMinutes(2));
        repeat.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "device_not_pending");
    }

    [Fact]
    public void EnsureCanDelete_RejectsCurrentAndApproved_AndAllowsNonActiveDevices()
    {
        var ownerId = Guid.NewGuid();
        var pending = Device.RequestEnrollment(
            Guid.NewGuid(), "android-pending-1", "Pending", DevicePlatform.Android, ownerId, BaseTime);
        var approved = Device.CreateApprovedBootstrap(
            Guid.NewGuid(), "android-approved-1", "Approved", DevicePlatform.Android, ownerId, BaseTime);
        var rejected = Device.RequestEnrollment(
            Guid.NewGuid(), "android-rejected-1", "Rejected", DevicePlatform.Android, ownerId, BaseTime);
        rejected.Reject(ownerId, "web-owner-01", BaseTime.AddMinutes(1), "Stale");
        var revoked = Device.CreateApprovedBootstrap(
            Guid.NewGuid(), "android-revoked-1", "Revoked", DevicePlatform.Android, ownerId, BaseTime);
        revoked.Revoke(ownerId, "web-owner-01", BaseTime.AddMinutes(1), "Replaced");

        var missingActorDevice = () => revoked.EnsureCanDelete(ownerId, " ");
        missingActorDevice.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "device_id_required");

        var deleteSelf = () => approved.EnsureCanDelete(ownerId, "android-approved-1");
        deleteSelf.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "cannot_delete_current_device");

        var deleteApproved = () => approved.EnsureCanDelete(ownerId, "web-owner-01");
        deleteApproved.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "cannot_delete_approved_device");

        pending.Invoking(d => d.EnsureCanDelete(ownerId, "web-owner-01")).Should().NotThrow();
        rejected.Invoking(d => d.EnsureCanDelete(ownerId, "web-owner-01")).Should().NotThrow();
        revoked.Invoking(d => d.EnsureCanDelete(ownerId, "web-owner-01")).Should().NotThrow();
    }
}
