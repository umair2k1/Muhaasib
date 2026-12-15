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

        var wrongUser = () => req.Cancel(Guid.NewGuid(), DateTimeOffset.UtcNow, "Not mine");
        wrongUser.Should().Throw<DomainException>()
            .Where(e => e.Code == "forbidden");

        req.Cancel(requesterId, DateTimeOffset.UtcNow, "Customer changed order");
        req.Decision.Should().Be(ApprovalDecision.Cancelled);
    }
}
