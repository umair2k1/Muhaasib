using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.FinanceOps;

/// <summary>
/// Employee salary advance or loan receivable aggregate (requirements §11.3).
/// Tracked separately from business expenses so disbursements and repayments are never double-counted as expenses.
/// </summary>
public class EmployeeAdvance
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid EmployeeUserId { get; private set; }
    public Guid? BranchId { get; private set; }
    public string AdvanceType { get; private set; } = default!;
    public decimal PrincipalAmount { get; private set; }
    public DateOnly AdvanceDate { get; private set; }
    public string Status { get; private set; } = EmployeeAdvanceStatus.Approved;
    public string? Notes { get; private set; }
    public Guid CreatedByUserId { get; private set; }
    public string? CreatedByDeviceId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid ApprovedByUserId { get; private set; }
    public string? ApprovedByDeviceId { get; private set; }
    public DateTimeOffset ApprovedAt { get; private set; }
    public Guid? DisbursedByUserId { get; private set; }
    public string? DisbursedByDeviceId { get; private set; }
    public DateTimeOffset? DisbursedAt { get; private set; }
    public DateOnly? DisbursementDate { get; private set; }
    public string? DisbursementPaymentMode { get; private set; }
    public Guid? DisbursementPaymentAccountId { get; private set; }
    public string? DisbursementReference { get; private set; }
    public DateTimeOffset? SettledAt { get; private set; }
    public Guid? CancelledByUserId { get; private set; }
    public string? CancelledByDeviceId { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }
    public string? CancelReason { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public uint RowVersion { get; private set; }

    private EmployeeAdvance() { }

    /// <summary>
    /// Creates an owner-approved advance or loan awaiting disbursement.
    /// Owner creation auto-approves immediately with full actor/device attribution.
    /// </summary>
    public static EmployeeAdvance CreateApproved(
        Guid tenantId,
        Guid employeeUserId,
        Guid? branchId,
        string advanceType,
        decimal principalAmount,
        DateOnly advanceDate,
        string? notes,
        Guid ownerUserId,
        string? ownerDeviceId,
        DateTimeOffset now)
    {
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("tenant_required", "Tenant ID is required.");
        if (employeeUserId == Guid.Empty)
            throw new DomainValidationException("invalid_employee_user_id", "Employee user ID is required.");
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Branch ID cannot be empty.");
        if (ownerUserId == Guid.Empty)
            throw new DomainValidationException("invalid_owner_user_id", "Owner user ID is required.");

        var normalizedDeviceId = AttributionNormalizer.Normalize(ownerDeviceId);
        if (string.IsNullOrWhiteSpace(normalizedDeviceId))
            throw new DomainValidationException("device_id_required", "A non-empty device identifier is required for employee advance operations.");

        var normalizedType = EmployeeAdvanceType.ValidateOrThrow(advanceType);
        var roundedAmount = Money.Round2(principalAmount);
        if (roundedAmount <= 0m || roundedAmount > EmployeeAdvanceLimits.MaxAmount)
            throw new DomainValidationException("invalid_advance_amount", $"Advance principal amount must be greater than zero and at most {EmployeeAdvanceLimits.MaxAmount:F2}.");
        if (advanceDate == default)
            throw new DomainValidationException("advance_date_required", "Advance date is required.");

        var normalizedNotes = NormalizeOptionalText(notes, EmployeeAdvanceLimits.MaxNotesLength, "invalid_advance_notes", "Notes");

        return new EmployeeAdvance
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            EmployeeUserId = employeeUserId,
            BranchId = branchId,
            AdvanceType = normalizedType,
            PrincipalAmount = roundedAmount,
            AdvanceDate = advanceDate,
            Status = EmployeeAdvanceStatus.Approved,
            Notes = normalizedNotes,
            CreatedByUserId = ownerUserId,
            CreatedByDeviceId = normalizedDeviceId,
            CreatedAt = now,
            ApprovedByUserId = ownerUserId,
            ApprovedByDeviceId = normalizedDeviceId,
            ApprovedAt = now,
            UpdatedAt = now
        };
    }

    public static EmployeeAdvance Rehydrate(
        Guid id,
        Guid tenantId,
        Guid employeeUserId,
        Guid? branchId,
        string advanceType,
        decimal principalAmount,
        DateOnly advanceDate,
        string status,
        string? notes,
        Guid createdByUserId,
        string? createdByDeviceId,
        DateTimeOffset createdAt,
        Guid approvedByUserId,
        string? approvedByDeviceId,
        DateTimeOffset approvedAt,
        Guid? disbursedByUserId,
        string? disbursedByDeviceId,
        DateTimeOffset? disbursedAt,
        DateOnly? disbursementDate,
        string? disbursementPaymentMode,
        Guid? disbursementPaymentAccountId,
        string? disbursementReference,
        DateTimeOffset? settledAt,
        Guid? cancelledByUserId,
        string? cancelledByDeviceId,
        DateTimeOffset? cancelledAt,
        string? cancelReason,
        DateTimeOffset updatedAt)
    {
        if (id == Guid.Empty || tenantId == Guid.Empty || employeeUserId == Guid.Empty
            || createdByUserId == Guid.Empty || approvedByUserId == Guid.Empty)
        {
            throw new DomainValidationException("invalid_employee_advance_record", "Employee advance required identifiers cannot be empty.");
        }
        if (branchId == Guid.Empty || disbursedByUserId == Guid.Empty
            || disbursementPaymentAccountId == Guid.Empty || cancelledByUserId == Guid.Empty)
        {
            throw new DomainValidationException("invalid_employee_advance_record", "Employee advance optional identifiers cannot be empty.");
        }

        var normalizedType = EmployeeAdvanceType.ValidateOrThrow(advanceType);
        var normalizedStatus = EmployeeAdvanceStatus.ValidateOrThrow(status);
        var roundedPrincipal = Money.Round2(principalAmount);
        if (roundedPrincipal <= 0m || roundedPrincipal > EmployeeAdvanceLimits.MaxAmount)
            throw new DomainValidationException("invalid_employee_advance_record", $"Employee advance principal must be greater than zero and at most {EmployeeAdvanceLimits.MaxAmount:F2}.");
        if (advanceDate == default)
            throw new DomainValidationException("invalid_employee_advance_record", "Employee advance date is required.");

        string? normalizedPaymentMode = null;
        if (!string.IsNullOrWhiteSpace(disbursementPaymentMode))
        {
            normalizedPaymentMode = ExpensePaymentMode.ValidateOrThrow(disbursementPaymentMode);
        }

        var hasDisbursement = disbursedByUserId.HasValue || disbursedAt.HasValue || disbursementDate.HasValue || normalizedPaymentMode is not null;
        if (normalizedStatus is EmployeeAdvanceStatus.Disbursed or EmployeeAdvanceStatus.Settled)
        {
            if (!disbursedByUserId.HasValue || !disbursedAt.HasValue || !disbursementDate.HasValue || normalizedPaymentMode is null)
                throw new DomainValidationException("invalid_employee_advance_record", $"'{normalizedStatus}' advances must retain complete disbursement details.");
        }
        else if (normalizedStatus == EmployeeAdvanceStatus.Approved && hasDisbursement)
        {
            throw new DomainValidationException("invalid_employee_advance_record", "Approved advances cannot have disbursement details yet.");
        }

        if (normalizedStatus == EmployeeAdvanceStatus.Settled && !settledAt.HasValue)
            throw new DomainValidationException("invalid_employee_advance_record", "Settled advances must retain a settlement timestamp.");
        if (normalizedStatus != EmployeeAdvanceStatus.Settled && settledAt.HasValue)
            throw new DomainValidationException("invalid_employee_advance_record", "Only settled advances may have a settlement timestamp.");

        if (normalizedStatus == EmployeeAdvanceStatus.Cancelled)
        {
            if (!cancelledByUserId.HasValue || !cancelledAt.HasValue)
                throw new DomainValidationException("invalid_employee_advance_record", "Cancelled advances must retain cancelling user and timestamp.");
        }
        else if (cancelledByUserId.HasValue || cancelledAt.HasValue || !string.IsNullOrWhiteSpace(cancelReason))
        {
            throw new DomainValidationException("invalid_employee_advance_record", "Only cancelled advances may have cancellation details.");
        }

        return new EmployeeAdvance
        {
            Id = id,
            TenantId = tenantId,
            EmployeeUserId = employeeUserId,
            BranchId = branchId,
            AdvanceType = normalizedType,
            PrincipalAmount = roundedPrincipal,
            AdvanceDate = advanceDate,
            Status = normalizedStatus,
            Notes = NormalizeOptionalText(notes, EmployeeAdvanceLimits.MaxNotesLength, "invalid_advance_notes", "Notes"),
            CreatedByUserId = createdByUserId,
            CreatedByDeviceId = AttributionNormalizer.Normalize(createdByDeviceId),
            CreatedAt = createdAt,
            ApprovedByUserId = approvedByUserId,
            ApprovedByDeviceId = AttributionNormalizer.Normalize(approvedByDeviceId),
            ApprovedAt = approvedAt,
            DisbursedByUserId = disbursedByUserId,
            DisbursedByDeviceId = AttributionNormalizer.Normalize(disbursedByDeviceId),
            DisbursedAt = disbursedAt,
            DisbursementDate = disbursementDate,
            DisbursementPaymentMode = normalizedPaymentMode,
            DisbursementPaymentAccountId = disbursementPaymentAccountId,
            DisbursementReference = NormalizeOptionalText(disbursementReference, EmployeeAdvanceLimits.MaxReferenceLength, "invalid_advance_reference", "Disbursement reference"),
            SettledAt = settledAt,
            CancelledByUserId = cancelledByUserId,
            CancelledByDeviceId = AttributionNormalizer.Normalize(cancelledByDeviceId),
            CancelledAt = cancelledAt,
            CancelReason = NormalizeOptionalText(cancelReason, EmployeeAdvanceLimits.MaxReasonLength, "invalid_cancel_reason", "Cancel reason"),
            UpdatedAt = updatedAt
        };
    }

    public void MarkDisbursed(
        Guid ownerUserId,
        string? ownerDeviceId,
        Guid? branchId,
        DateOnly disbursementDate,
        string paymentMode,
        Guid? paymentAccountId,
        string? reference,
        DateTimeOffset now)
    {
        if (Status != EmployeeAdvanceStatus.Approved)
            throw new DomainValidationException("employee_advance_not_approved", $"Only Approved advances can be disbursed (current status: '{Status}').");
        if (ownerUserId == Guid.Empty)
            throw new DomainValidationException("invalid_owner_user_id", "Owner user ID is required.");
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Branch ID cannot be empty.");
        if (paymentAccountId == Guid.Empty)
            throw new DomainValidationException("invalid_payment_account_id", "Payment account ID cannot be empty.");
        if (disbursementDate == default)
            throw new DomainValidationException("advance_disbursement_date_required", "Disbursement date is required.");
        if (disbursementDate < AdvanceDate)
            throw new DomainValidationException("disbursement_date_before_advance_date", "Disbursement date cannot be earlier than the advance date.");

        var normalizedDeviceId = AttributionNormalizer.Normalize(ownerDeviceId);
        if (string.IsNullOrWhiteSpace(normalizedDeviceId))
            throw new DomainValidationException("device_id_required", "A non-empty device identifier is required to disburse an advance.");

        var normalizedPaymentMode = ExpensePaymentMode.ValidateOrThrow(paymentMode);
        var normalizedReference = NormalizeOptionalText(reference, EmployeeAdvanceLimits.MaxReferenceLength, "invalid_advance_reference", "Disbursement reference");

        BranchId = branchId ?? BranchId;
        Status = EmployeeAdvanceStatus.Disbursed;
        DisbursedByUserId = ownerUserId;
        DisbursedByDeviceId = normalizedDeviceId;
        DisbursedAt = now;
        DisbursementDate = disbursementDate;
        DisbursementPaymentMode = normalizedPaymentMode;
        DisbursementPaymentAccountId = paymentAccountId;
        DisbursementReference = normalizedReference;
        UpdatedAt = now;
    }

    public void Cancel(Guid ownerUserId, string? ownerDeviceId, string? reason, DateTimeOffset now)
    {
        if (Status != EmployeeAdvanceStatus.Approved)
            throw new DomainValidationException("employee_advance_cannot_cancel", $"Only undisbursed Approved advances can be cancelled (current status: '{Status}'). Use a reversal for disbursed advances.");
        if (ownerUserId == Guid.Empty)
            throw new DomainValidationException("invalid_owner_user_id", "Owner user ID is required.");

        var normalizedDeviceId = AttributionNormalizer.Normalize(ownerDeviceId);
        if (string.IsNullOrWhiteSpace(normalizedDeviceId))
            throw new DomainValidationException("device_id_required", "A non-empty device identifier is required to cancel an advance.");

        var normalizedReason = NormalizeRequiredText(reason, EmployeeAdvanceLimits.MaxReasonLength, "cancel_reason_required", "invalid_cancel_reason", "Cancellation reason");

        Status = EmployeeAdvanceStatus.Cancelled;
        CancelledByUserId = ownerUserId;
        CancelledByDeviceId = normalizedDeviceId;
        CancelledAt = now;
        CancelReason = normalizedReason;
        UpdatedAt = now;
    }

    public void MarkDisbursementReversed(Guid ownerUserId, string? ownerDeviceId, string? reason, DateTimeOffset now)
    {
        if (Status != EmployeeAdvanceStatus.Disbursed)
            throw new DomainValidationException("employee_advance_not_disbursed", $"Only Disbursed advances can have their disbursement reversed (current status: '{Status}').");
        if (ownerUserId == Guid.Empty)
            throw new DomainValidationException("invalid_owner_user_id", "Owner user ID is required.");

        var normalizedDeviceId = AttributionNormalizer.Normalize(ownerDeviceId);
        if (string.IsNullOrWhiteSpace(normalizedDeviceId))
            throw new DomainValidationException("device_id_required", "A non-empty device identifier is required to reverse an advance disbursement.");

        var normalizedReason = NormalizeRequiredText(reason, EmployeeAdvanceLimits.MaxReasonLength, "reversal_reason_required", "invalid_reversal_reason", "Reversal reason");

        Status = EmployeeAdvanceStatus.Cancelled;
        SettledAt = null;
        CancelledByUserId = ownerUserId;
        CancelledByDeviceId = normalizedDeviceId;
        CancelledAt = now;
        CancelReason = normalizedReason;
        UpdatedAt = now;
    }

    public void ReconcileBalanceStatus(decimal outstandingBalance, DateTimeOffset now)
    {
        var rounded = Money.Round2(outstandingBalance);
        if (rounded < 0m)
            throw new DomainValidationException("repayment_exceeds_outstanding", "Repayment or deduction cannot exceed the outstanding advance balance.");

        // Always advance UpdatedAt by at least 1 microsecond so PostgreSQL emits an UPDATE
        // and bumps xmin/RowVersion even for partial balance changes that keep Status = Disbursed.
        UpdatedAt = now > UpdatedAt ? now : UpdatedAt.AddTicks(10);

        if (Status == EmployeeAdvanceStatus.Disbursed && rounded == 0m)
        {
            Status = EmployeeAdvanceStatus.Settled;
            SettledAt = now;
        }
        else if (Status == EmployeeAdvanceStatus.Settled && rounded > 0m)
        {
            Status = EmployeeAdvanceStatus.Disbursed;
            SettledAt = null;
        }
    }

    internal static string? NormalizeOptionalText(string? value, int maxLength, string errorCode, string label)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        if (value.Contains('\0', StringComparison.Ordinal))
            throw new DomainValidationException(errorCode, $"{label} cannot contain NUL characters.");

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
            throw new DomainValidationException(errorCode, $"{label} cannot exceed {maxLength} characters.");

        return trimmed;
    }

    public static string NormalizeRequiredText(string? value, int maxLength, string requiredCode, string invalidCode, string label)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new DomainValidationException(requiredCode, $"{label} is required.");

        return NormalizeOptionalText(value, maxLength, invalidCode, label)!;
    }
}
