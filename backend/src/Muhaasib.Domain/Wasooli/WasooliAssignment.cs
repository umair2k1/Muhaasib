using Muhaasib.Domain.Common;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Wasooli;

/// <summary>
/// Assigns a customer to a worker for collection visits (wasooli), optionally scoped to a branch
/// and carrying an optional target amount and due date (requirements §10.1).
/// </summary>
public class WasooliAssignment
{
    public const int MaxNotesLength = 500;
    public const int MaxCancelReasonLength = 500;
    public const decimal MaxAmount = 9_999_999_999_999_999.99m;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid WorkerUserId { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid? BranchId { get; private set; }
    public decimal? TargetAmount { get; private set; }
    public DateOnly? DueDate { get; private set; }
    public string? Notes { get; private set; }
    public string Status { get; private set; } = WasooliAssignmentStatus.Active;
    public Guid AssignedByUserId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }
    public Guid? CancelledByUserId { get; private set; }
    public string? CancelReason { get; private set; }
    public uint RowVersion { get; private set; }

    private WasooliAssignment() { }

    public static WasooliAssignment Create(
        Guid tenantId,
        Guid workerUserId,
        Guid customerId,
        Guid assignedByUserId,
        DateTimeOffset createdAt,
        Guid? branchId = null,
        decimal? targetAmount = null,
        DateOnly? dueDate = null,
        string? notes = null)
    {
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (workerUserId == Guid.Empty)
            throw new DomainValidationException("invalid_worker_user_id", "Worker user ID is required.");
        if (customerId == Guid.Empty)
            throw new DomainValidationException("invalid_customer_id", "Customer ID is required.");
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Branch ID cannot be empty when supplied.");
        if (assignedByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "Assigned-by user ID is required.");

        var normalizedTarget = ValidateTargetAmount(targetAmount);
        var normalizedNotes = CustomerAccountPayment.NormalizeText(
            notes, MaxNotesLength, "invalid_wasooli_notes", "Assignment notes");

        return new WasooliAssignment
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            WorkerUserId = workerUserId,
            CustomerId = customerId,
            BranchId = branchId,
            TargetAmount = normalizedTarget,
            DueDate = dueDate,
            Notes = normalizedNotes,
            Status = WasooliAssignmentStatus.Active,
            AssignedByUserId = assignedByUserId,
            CreatedAt = createdAt,
            UpdatedAt = createdAt
        };
    }

    public static WasooliAssignment Rehydrate(
        Guid id,
        Guid tenantId,
        Guid workerUserId,
        Guid customerId,
        Guid? branchId,
        decimal? targetAmount,
        DateOnly? dueDate,
        string? notes,
        string status,
        Guid assignedByUserId,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? completedAt,
        DateTimeOffset? cancelledAt,
        Guid? cancelledByUserId,
        string? cancelReason)
    {
        if (!WasooliAssignmentStatus.TryNormalize(status, out var canonicalStatus))
            throw new DomainValidationException("invalid_wasooli_assignment_status", $"Invalid assignment status '{status}'.");
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Branch ID cannot be empty when supplied.");

        if (targetAmount.HasValue && decimal.Round(targetAmount.Value, 2) != targetAmount.Value)
            throw new DomainValidationException("invalid_target_amount", "Collection target amount must have at most 2 decimal places.");

        return new WasooliAssignment
        {
            Id = id,
            TenantId = tenantId,
            WorkerUserId = workerUserId,
            CustomerId = customerId,
            BranchId = branchId,
            TargetAmount = ValidateTargetAmount(targetAmount),
            DueDate = dueDate,
            Notes = CustomerAccountPayment.NormalizeText(notes, MaxNotesLength, "invalid_wasooli_notes", "Assignment notes"),
            Status = canonicalStatus,
            AssignedByUserId = assignedByUserId,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt,
            CompletedAt = completedAt,
            CancelledAt = cancelledAt,
            CancelledByUserId = cancelledByUserId,
            CancelReason = CustomerAccountPayment.NormalizeText(cancelReason, MaxCancelReasonLength, "invalid_cancel_reason", "Cancel reason")
        };
    }

    public void UpdateDetails(
        decimal? targetAmount,
        bool updateTargetAmount,
        DateOnly? dueDate,
        bool updateDueDate,
        string? notes,
        bool updateNotes,
        DateTimeOffset updatedAt)
    {
        if (Status != WasooliAssignmentStatus.Active)
            throw new DomainValidationException("wasooli_assignment_not_active", $"Cannot update assignment in status '{Status}'.");

        if (updateTargetAmount)
            TargetAmount = ValidateTargetAmount(targetAmount);
        if (updateDueDate)
            DueDate = dueDate;
        if (updateNotes)
            Notes = CustomerAccountPayment.NormalizeText(notes, MaxNotesLength, "invalid_wasooli_notes", "Assignment notes");

        UpdatedAt = updatedAt;
    }

    public void MarkCompleted(DateTimeOffset completedAt)
    {
        if (Status != WasooliAssignmentStatus.Active)
            throw new DomainValidationException("wasooli_assignment_not_active", $"Cannot complete assignment in status '{Status}'.");

        Status = WasooliAssignmentStatus.Completed;
        CompletedAt = completedAt;
        UpdatedAt = completedAt;
    }

    public void Cancel(Guid cancelledByUserId, string? reason, DateTimeOffset cancelledAt)
    {
        if (cancelledByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "Cancelled-by user ID is required.");
        if (Status != WasooliAssignmentStatus.Active)
            throw new DomainValidationException("wasooli_assignment_not_active", $"Cannot cancel assignment in status '{Status}'.");

        var normalizedReason = CustomerAccountPayment.NormalizeText(
            reason, MaxCancelReasonLength, "invalid_cancel_reason", "Cancel reason");

        Status = WasooliAssignmentStatus.Cancelled;
        CancelledByUserId = cancelledByUserId;
        CancelReason = normalizedReason;
        CancelledAt = cancelledAt;
        UpdatedAt = cancelledAt;
    }

    private static decimal? ValidateTargetAmount(decimal? amount)
    {
        if (!amount.HasValue) return null;
        var rounded = Money.Round2(amount.Value);
        if (rounded <= 0m || rounded > MaxAmount)
            throw new DomainValidationException("invalid_target_amount", "Collection target amount must be positive and within numeric(18,2).");
        return rounded;
    }
}
