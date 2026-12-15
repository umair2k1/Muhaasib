using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Approvals;

/// <summary>
/// Shared owner-approval request aggregate (requirements §4.4) enforcing server-clock timestamps,
/// single-decision immutability, and strict no-self-approval / no-self-rejection invariants.
/// </summary>
public class ApprovalRequest
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid? BranchId { get; private set; }
    public string OperationType { get; private set; } = default!;
    public string EntityType { get; private set; } = default!;
    public string? EntityId { get; private set; }
    public Guid RequesterUserId { get; private set; }
    public string? RequesterDeviceId { get; private set; }
    public DateTimeOffset RequestedAt { get; private set; }
    public decimal? RequestedValue { get; private set; }
    public decimal? BaselineValue { get; private set; }
    public string? RequestReason { get; private set; }
    public string? MetadataJson { get; private set; }
    public string Decision { get; private set; } = ApprovalDecision.Pending;
    public Guid? ApproverUserId { get; private set; }
    public string? ApproverDeviceId { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }
    public string? DecisionComment { get; private set; }
    public uint RowVersion { get; private set; }

    private ApprovalRequest() { }

    public static ApprovalRequest Create(
        Guid tenantId,
        Guid? branchId,
        string operationType,
        string entityType,
        string? entityId,
        Guid requesterUserId,
        string? requesterDeviceId,
        DateTimeOffset requestedAt,
        decimal? requestedValue = null,
        decimal? baselineValue = null,
        string? requestReason = null,
        string? metadataJson = null)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (requesterUserId == Guid.Empty)
            throw new ArgumentException("RequesterUserId is required.", nameof(requesterUserId));
        if (string.IsNullOrWhiteSpace(operationType))
            throw new ArgumentException("OperationType is required.", nameof(operationType));
        if (string.IsNullOrWhiteSpace(entityType))
            throw new ArgumentException("EntityType is required.", nameof(entityType));

        return new ApprovalRequest
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = branchId,
            OperationType = operationType.Trim(),
            EntityType = entityType.Trim(),
            EntityId = string.IsNullOrWhiteSpace(entityId) ? null : entityId.Trim(),
            RequesterUserId = requesterUserId,
            RequesterDeviceId = string.IsNullOrWhiteSpace(requesterDeviceId) ? null : requesterDeviceId.Trim(),
            RequestedAt = requestedAt,
            RequestedValue = requestedValue.HasValue ? Money.Round2(requestedValue.Value) : null,
            BaselineValue = baselineValue.HasValue ? Money.Round2(baselineValue.Value) : null,
            RequestReason = string.IsNullOrWhiteSpace(requestReason) ? null : requestReason.Trim(),
            MetadataJson = string.IsNullOrWhiteSpace(metadataJson) ? null : metadataJson,
            Decision = ApprovalDecision.Pending
        };
    }

    public static ApprovalRequest Rehydrate(
        Guid id,
        Guid tenantId,
        Guid? branchId,
        string operationType,
        string entityType,
        string? entityId,
        Guid requesterUserId,
        string? requesterDeviceId,
        DateTimeOffset requestedAt,
        decimal? requestedValue,
        decimal? baselineValue,
        string? requestReason,
        string? metadataJson,
        string decision,
        Guid? approverUserId,
        string? approverDeviceId,
        DateTimeOffset? decidedAt,
        string? decisionComment)
    {
        return new ApprovalRequest
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            OperationType = operationType,
            EntityType = entityType,
            EntityId = entityId,
            RequesterUserId = requesterUserId,
            RequesterDeviceId = requesterDeviceId,
            RequestedAt = requestedAt,
            RequestedValue = requestedValue,
            BaselineValue = baselineValue,
            RequestReason = requestReason,
            MetadataJson = metadataJson,
            Decision = decision,
            ApproverUserId = approverUserId,
            ApproverDeviceId = approverDeviceId,
            DecidedAt = decidedAt,
            DecisionComment = decisionComment
        };
    }

    public void Approve(Guid approverUserId, string? approverDeviceId, DateTimeOffset decidedAt, string? comment = null)
    {
        EnsureCanDecide(approverUserId);
        Decision = ApprovalDecision.Approved;
        ApproverUserId = approverUserId;
        ApproverDeviceId = string.IsNullOrWhiteSpace(approverDeviceId) ? null : approverDeviceId.Trim();
        DecidedAt = decidedAt;
        DecisionComment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
    }

    public void Reject(Guid approverUserId, string? approverDeviceId, DateTimeOffset decidedAt, string? comment = null)
    {
        EnsureCanDecide(approverUserId);
        Decision = ApprovalDecision.Rejected;
        ApproverUserId = approverUserId;
        ApproverDeviceId = string.IsNullOrWhiteSpace(approverDeviceId) ? null : approverDeviceId.Trim();
        DecidedAt = decidedAt;
        DecisionComment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
    }

    public void Cancel(Guid actorUserId, DateTimeOffset decidedAt, string? comment = null)
    {
        if (Decision != ApprovalDecision.Pending)
            throw new DomainValidationException("approval_not_pending", $"Approval request is already '{Decision}'.");
        if (actorUserId == Guid.Empty || actorUserId != RequesterUserId)
            throw new DomainException("forbidden", "Only the original requester can cancel a pending approval request.");

        Decision = ApprovalDecision.Cancelled;
        DecidedAt = decidedAt;
        DecisionComment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
    }

    private void EnsureCanDecide(Guid approverUserId)
    {
        if (approverUserId == Guid.Empty)
            throw new ArgumentException("ApproverUserId is required.", nameof(approverUserId));
        if (Decision != ApprovalDecision.Pending)
            throw new DomainValidationException("approval_not_pending", $"Approval request is already '{Decision}'.");
        if (approverUserId == RequesterUserId)
            throw new DomainValidationException("self_approval_not_allowed", "Requester cannot approve or reject their own approval request.");
    }
}
