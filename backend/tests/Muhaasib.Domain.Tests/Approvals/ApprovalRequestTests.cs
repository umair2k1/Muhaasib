using FluentAssertions;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Tests.Approvals;

public class ApprovalRequestTests
{
    private static ApprovalRequest CreateSample(Guid? requesterId = null) => ApprovalRequest.Create(
        Guid.NewGuid(),
        Guid.NewGuid(),
        ApprovalOperationTypes.ExcessDiscount,
        "Sale",
        "INV-001",
        requesterId ?? Guid.NewGuid(),
        "android-dev-1",
        new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero),
        requestedValue: 750m,
        baselineValue: 500m,
        requestReason: "VIP customer festival discount");

    [Fact]
    public void Approve_ByAnotherOwner_RecordsAuditMetadataAndPreventsSecondDecision()
    {
        var requesterId = Guid.NewGuid();
        var coOwnerId = Guid.NewGuid();
        var req = CreateSample(requesterId);

        var decidedAt = new DateTimeOffset(2026, 12, 15, 10, 5, 0, TimeSpan.Zero);
        req.Approve(coOwnerId, "web-owner-1", decidedAt, "Verified customer history");

        req.Decision.Should().Be(ApprovalDecision.Approved);
        req.ApproverUserId.Should().Be(coOwnerId);
        req.ApproverDeviceId.Should().Be("web-owner-1");
        req.DecidedAt.Should().Be(decidedAt);
        req.DecisionComment.Should().Be("Verified customer history");

        var secondDecision = () => req.Reject(Guid.NewGuid(), "web-owner-2", decidedAt.AddMinutes(1), "Changed mind");
        secondDecision.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "approval_not_pending");
    }

    [Fact]
    public void SelfApproveOrSelfReject_ThrowsSelfApprovalNotAllowed()
    {
        var ownerA = Guid.NewGuid();
        var req = CreateSample(ownerA);
        var decidedAt = DateTimeOffset.UtcNow;

        var selfApprove = () => req.Approve(ownerA, "dev-1", decidedAt, "Self approve");
        selfApprove.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "self_approval_not_allowed");

        var selfReject = () => req.Reject(ownerA, "dev-1", decidedAt, "Self reject");
        selfReject.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "self_approval_not_allowed");

        req.Decision.Should().Be(ApprovalDecision.Pending);
    }

    [Fact]
    public void Cancel_ByRequesterSucceeds_ByAnotherUserThrowsForbidden()
    {
        var requesterId = Guid.NewGuid();
        var req = CreateSample(requesterId);
        var decidedAt = new DateTimeOffset(2026, 12, 15, 10, 10, 0, TimeSpan.Zero);

        var wrongUser = () => req.Cancel(Guid.NewGuid(), "web-dev-2", decidedAt, "Not mine");
        wrongUser.Should().Throw<DomainException>()
            .Where(e => e.Code == "forbidden");

        req.Cancel(requesterId, "web-dev-2", decidedAt, "Customer changed order");
        req.Decision.Should().Be(ApprovalDecision.Cancelled);
        req.RequesterDeviceId.Should().Be("android-dev-1");
        req.ApproverUserId.Should().BeNull();
        req.ApproverDeviceId.Should().BeNull();
    }

    [Fact]
    public void BlankDeviceId_OnCreateApproveRejectOrCancel_ThrowsDeviceIdRequired()
    {
        var requesterId = Guid.NewGuid();
        var timestamp = new DateTimeOffset(2026, 12, 15, 10, 15, 0, TimeSpan.Zero);

        var blankCreate = () => ApprovalRequest.Create(
            Guid.NewGuid(), Guid.NewGuid(), ApprovalOperationTypes.ExcessDiscount,
            "Sale", "INV-002", requesterId, "   ", timestamp);
        blankCreate.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "device_id_required");

        var req = CreateSample(requesterId);
        var blankApprove = () => req.Approve(Guid.NewGuid(), "", timestamp);
        blankApprove.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "device_id_required");

        var blankReject = () => req.Reject(Guid.NewGuid(), null, timestamp);
        blankReject.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "device_id_required");

        var blankCancel = () => req.Cancel(requesterId, " ", timestamp);
        blankCancel.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "device_id_required");
    }

    [Fact]
    public void Rehydrate_InvalidDecisionEvidence_ThrowsInvalidApprovalRecord()
    {
        var requesterId = Guid.NewGuid();
        var requestedAt = new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);

        var approvedWithoutApprover = () => ApprovalRequest.Rehydrate(
            Guid.NewGuid(), Guid.NewGuid(), null, ApprovalOperationTypes.ExcessDiscount,
            "Sale", "INV-003", requesterId, "dev-1", requestedAt, 100m, 50m,
            "Discount", null, ApprovalDecision.Approved, null, "dev-2", requestedAt.AddMinutes(1), "ok");
        approvedWithoutApprover.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_approval_record");

        var approvedBySelf = () => ApprovalRequest.Rehydrate(
            Guid.NewGuid(), Guid.NewGuid(), null, ApprovalOperationTypes.ExcessDiscount,
            "Sale", "INV-003", requesterId, "dev-1", requestedAt, 100m, 50m,
            "Discount", null, ApprovalDecision.Approved, requesterId, "dev-2", requestedAt.AddMinutes(1), "self");
        approvedBySelf.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_approval_record");

        var cancelledWithApprover = () => ApprovalRequest.Rehydrate(
            Guid.NewGuid(), Guid.NewGuid(), null, ApprovalOperationTypes.ExcessDiscount,
            "Sale", "INV-003", requesterId, "dev-1", requestedAt, 100m, 50m,
            "Discount", null, ApprovalDecision.Cancelled, Guid.NewGuid(), "dev-2", requestedAt.AddMinutes(1), "cancel");
        cancelledWithApprover.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_approval_record");

        var lowercaseApprovedWithoutApprover = () => ApprovalRequest.Rehydrate(
            Guid.NewGuid(), Guid.NewGuid(), null, ApprovalOperationTypes.ExcessDiscount,
            "Sale", "INV-004", requesterId, "dev-1", requestedAt, 100m, 50m,
            "Discount", null, "approved", null, "dev-2", requestedAt.AddMinutes(1), "ok");
        lowercaseApprovedWithoutApprover.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_approval_record");

        var lowercaseValid = ApprovalRequest.Rehydrate(
            Guid.NewGuid(), Guid.NewGuid(), null, ApprovalOperationTypes.ExcessDiscount,
            "Sale", "INV-005", requesterId, "dev-1", requestedAt, 100m, 50m,
            "Discount", null, "approved", Guid.NewGuid(), "dev-2", requestedAt.AddMinutes(1), "ok");
        lowercaseValid.Decision.Should().Be(ApprovalDecision.Approved);
    }
}
