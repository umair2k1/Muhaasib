using Muhaasib.Domain.Common;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Wasooli;

/// <summary>
/// Tracks a cash deposit handed over by a worker to a cash-holding shop.
/// Only the verified amount leaves the worker's cash-in-hand ledger and enters shop cash;
/// shortfalls remain visible in worker cash-in-hand until reconciled (requirements §10.3).
/// </summary>
public class WasooliDeposit
{
    public const int MaxNotesLength = 500;
    public const decimal MaxAmount = 9_999_999_999_999_999.99m;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid WorkerUserId { get; private set; }
    public Guid BranchId { get; private set; }
    public decimal DeclaredDepositAmount { get; private set; }
    public decimal? VerifiedAmount { get; private set; }
    public decimal? DiscrepancyAmount { get; private set; }
    public string Source { get; private set; } = default!;
    public string Status { get; private set; } = WasooliDepositStatus.PendingVerification;
    public DateOnly DepositDate { get; private set; }
    public Guid SubmittedByUserId { get; private set; }
    public DateTimeOffset SubmittedAt { get; private set; }
    public Guid? VerifiedByUserId { get; private set; }
    public DateTimeOffset? VerifiedAt { get; private set; }
    public string? Notes { get; private set; }
    public string? VerificationNotes { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public string? IdempotencyKey { get; private set; }
    public uint RowVersion { get; private set; }

    private WasooliDeposit() { }

    public static WasooliDeposit Submit(
        Guid tenantId,
        Guid workerUserId,
        Guid branchId,
        decimal declaredDepositAmount,
        DateOnly depositDate,
        Guid submittedByUserId,
        DateTimeOffset submittedAt,
        string? notes = null,
        string? deviceId = null,
        string? operationId = null,
        string? idempotencyKey = null)
    {
        ValidateCoreIds(tenantId, workerUserId, branchId, submittedByUserId);
        var amount = ValidatePositiveAmount(declaredDepositAmount, "invalid_deposit_amount", "Declared deposit amount");

        return new WasooliDeposit
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            WorkerUserId = workerUserId,
            BranchId = branchId,
            DeclaredDepositAmount = amount,
            Source = WasooliDepositSource.WorkerSubmitted,
            Status = WasooliDepositStatus.PendingVerification,
            DepositDate = depositDate,
            SubmittedByUserId = submittedByUserId,
            SubmittedAt = submittedAt,
            Notes = CustomerAccountPayment.NormalizeText(notes, MaxNotesLength, "invalid_wasooli_notes", "Deposit notes"),
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            IdempotencyKey = AttributionNormalizer.Normalize(idempotencyKey)
        };
    }

    public static WasooliDeposit CreateDirectEntryVerified(
        Guid tenantId,
        Guid workerUserId,
        Guid branchId,
        decimal amount,
        DateOnly depositDate,
        Guid ownerUserId,
        DateTimeOffset recordedAt,
        string? notes = null,
        string? deviceId = null,
        string? operationId = null,
        string? idempotencyKey = null)
    {
        ValidateCoreIds(tenantId, workerUserId, branchId, ownerUserId);
        var normalizedAmount = ValidatePositiveAmount(amount, "invalid_deposit_amount", "Deposit amount");
        var normalizedNotes = CustomerAccountPayment.NormalizeText(notes, MaxNotesLength, "invalid_wasooli_notes", "Deposit notes");

        return new WasooliDeposit
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            WorkerUserId = workerUserId,
            BranchId = branchId,
            DeclaredDepositAmount = normalizedAmount,
            VerifiedAmount = normalizedAmount,
            DiscrepancyAmount = 0m,
            Source = WasooliDepositSource.OwnerDirectEntry,
            Status = WasooliDepositStatus.Verified,
            DepositDate = depositDate,
            SubmittedByUserId = ownerUserId,
            SubmittedAt = recordedAt,
            VerifiedByUserId = ownerUserId,
            VerifiedAt = recordedAt,
            Notes = normalizedNotes,
            VerificationNotes = "Direct owner entry handover verified at entry.",
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            IdempotencyKey = AttributionNormalizer.Normalize(idempotencyKey)
        };
    }

    public static WasooliDeposit Rehydrate(
        Guid id,
        Guid tenantId,
        Guid workerUserId,
        Guid branchId,
        decimal declaredDepositAmount,
        decimal? verifiedAmount,
        decimal? discrepancyAmount,
        string source,
        string status,
        DateOnly depositDate,
        Guid submittedByUserId,
        DateTimeOffset submittedAt,
        Guid? verifiedByUserId,
        DateTimeOffset? verifiedAt,
        string? notes,
        string? verificationNotes,
        string? deviceId = null,
        string? operationId = null,
        string? idempotencyKey = null)
    {
        ValidateCoreIds(tenantId, workerUserId, branchId, submittedByUserId);
        if (!WasooliDepositSource.TryNormalize(source, out var canonicalSource))
            throw new DomainValidationException("invalid_wasooli_source", $"Unknown deposit source '{source}'.");
        if (!WasooliDepositStatus.TryNormalize(status, out var canonicalStatus))
            throw new DomainValidationException("invalid_wasooli_deposit_status", $"Unknown deposit status '{status}'.");

        var declared = ValidateExact2dpPositiveAmount(declaredDepositAmount, "invalid_deposit_amount", "Declared deposit amount");

        if (canonicalStatus == WasooliDepositStatus.PendingVerification)
        {
            if (verifiedAmount.HasValue || discrepancyAmount.HasValue || verifiedByUserId.HasValue || verifiedAt.HasValue)
                throw new DomainValidationException("invalid_wasooli_deposit_record", "Pending deposits cannot carry verification fields.");
        }
        else if (canonicalStatus == WasooliDepositStatus.Verified)
        {
            if (!verifiedAmount.HasValue || !discrepancyAmount.HasValue)
                throw new DomainValidationException("invalid_wasooli_deposit_record", "Verified deposits must include verified and discrepancy amounts.");
            if (decimal.Round(verifiedAmount.Value, 2) != verifiedAmount.Value || decimal.Round(discrepancyAmount.Value, 2) != discrepancyAmount.Value)
                throw new DomainValidationException("invalid_wasooli_deposit_record", "Verified and discrepancy amounts must have at most 2 decimal places.");
            if (verifiedAmount.Value <= 0m || verifiedAmount.Value > declared)
                throw new DomainValidationException("invalid_wasooli_deposit_record", "Verified deposit amount must be > 0 and <= declared amount.");
            if (discrepancyAmount.Value != declared - verifiedAmount.Value)
                throw new DomainValidationException("invalid_wasooli_deposit_record", "Deposit discrepancy must equal declared minus verified amount.");
            if (!verifiedByUserId.HasValue || verifiedByUserId.Value == Guid.Empty || !verifiedAt.HasValue)
                throw new DomainValidationException("invalid_wasooli_deposit_record", "Verified deposits must retain verifier and timestamp.");
            if (canonicalSource == WasooliDepositSource.WorkerSubmitted &&
                (verifiedByUserId.Value == workerUserId || verifiedByUserId.Value == submittedByUserId))
                throw new DomainValidationException("invalid_wasooli_deposit_record", "Worker-submitted deposits cannot be self-verified.");
        }
        else if (canonicalStatus == WasooliDepositStatus.Rejected)
        {
            if (!verifiedAmount.HasValue || !discrepancyAmount.HasValue)
                throw new DomainValidationException("invalid_wasooli_deposit_record", "Rejected deposits must include verified and discrepancy amounts.");
            if (decimal.Round(verifiedAmount.Value, 2) != verifiedAmount.Value || decimal.Round(discrepancyAmount.Value, 2) != discrepancyAmount.Value)
                throw new DomainValidationException("invalid_wasooli_deposit_record", "Verified and discrepancy amounts must have at most 2 decimal places.");
            if (verifiedAmount.Value != 0m || discrepancyAmount.Value != declared)
                throw new DomainValidationException("invalid_wasooli_deposit_record", "Rejected deposits must record verifiedAmount = 0 and discrepancy = declared amount.");
            if (!verifiedByUserId.HasValue || verifiedByUserId.Value == Guid.Empty || !verifiedAt.HasValue)
                throw new DomainValidationException("invalid_wasooli_deposit_record", "Rejected deposits must retain verifier and timestamp.");
            if (canonicalSource == WasooliDepositSource.WorkerSubmitted &&
                (verifiedByUserId.Value == workerUserId || verifiedByUserId.Value == submittedByUserId))
                throw new DomainValidationException("invalid_wasooli_deposit_record", "Worker-submitted deposits cannot be self-rejected.");
        }

        return new WasooliDeposit
        {
            Id = id,
            TenantId = tenantId,
            WorkerUserId = workerUserId,
            BranchId = branchId,
            DeclaredDepositAmount = declared,
            VerifiedAmount = verifiedAmount,
            DiscrepancyAmount = discrepancyAmount,
            Source = canonicalSource,
            Status = canonicalStatus,
            DepositDate = depositDate,
            SubmittedByUserId = submittedByUserId,
            SubmittedAt = submittedAt,
            VerifiedByUserId = verifiedByUserId,
            VerifiedAt = verifiedAt,
            Notes = CustomerAccountPayment.NormalizeText(notes, MaxNotesLength, "invalid_wasooli_notes", "Deposit notes"),
            VerificationNotes = CustomerAccountPayment.NormalizeText(verificationNotes, MaxNotesLength, "invalid_verification_notes", "Verification notes"),
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            IdempotencyKey = AttributionNormalizer.Normalize(idempotencyKey)
        };
    }

    public void Verify(Guid verifierUserId, decimal verifiedAmount, DateTimeOffset verifiedAt, string? notes = null)
    {
        EnsureCanDecide(verifierUserId);

        var rounded = Money.Round2(verifiedAmount);
        if (rounded <= 0m)
            throw new DomainValidationException("invalid_verified_amount", "Verified amount must be positive. Use reject when no cash was received.");
        if (rounded > DeclaredDepositAmount)
            throw new DomainValidationException("invalid_verified_amount", "Verified amount cannot exceed the declared deposit amount. Record excess cash as a new collection first.");

        var discrepancy = DeclaredDepositAmount - rounded;
        var normalizedNotes = CustomerAccountPayment.NormalizeText(
            notes, MaxNotesLength, "invalid_verification_notes", "Verification notes");

        if (discrepancy > 0m && string.IsNullOrWhiteSpace(normalizedNotes))
            throw new DomainValidationException("discrepancy_reason_required", "A reason is required when verified cash is less than the declared deposit amount.");

        Status = WasooliDepositStatus.Verified;
        VerifiedAmount = rounded;
        DiscrepancyAmount = discrepancy;
        VerifiedByUserId = verifierUserId;
        VerifiedAt = verifiedAt;
        VerificationNotes = normalizedNotes;
    }

    public void Reject(Guid verifierUserId, DateTimeOffset rejectedAt, string? reason)
    {
        EnsureCanDecide(verifierUserId);

        var normalizedReason = CustomerAccountPayment.NormalizeText(
            reason, MaxNotesLength, "invalid_verification_notes", "Rejection reason");
        if (string.IsNullOrWhiteSpace(normalizedReason))
            throw new DomainValidationException("discrepancy_reason_required", "A reason is required to reject a cash deposit.");

        Status = WasooliDepositStatus.Rejected;
        VerifiedAmount = 0m;
        DiscrepancyAmount = DeclaredDepositAmount;
        VerifiedByUserId = verifierUserId;
        VerifiedAt = rejectedAt;
        VerificationNotes = normalizedReason;
    }

    private void EnsureCanDecide(Guid verifierUserId)
    {
        if (verifierUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "Verifier user ID is required.");
        if (Status != WasooliDepositStatus.PendingVerification)
            throw new DomainValidationException("wasooli_deposit_not_pending", $"Deposit is already '{Status}'.");
        if (verifierUserId == WorkerUserId || verifierUserId == SubmittedByUserId)
            throw new DomainValidationException("self_verification_not_allowed", "Workers cannot verify or reject their own cash deposits.");
    }

    private static void ValidateCoreIds(Guid tenantId, Guid workerUserId, Guid branchId, Guid actorUserId)
    {
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (workerUserId == Guid.Empty)
            throw new DomainValidationException("invalid_worker_user_id", "Worker user ID is required.");
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Shop branch ID is required.");
        if (actorUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "User ID is required.");
    }

    private static decimal ValidatePositiveAmount(decimal amount, string code, string label)
    {
        var rounded = Money.Round2(amount);
        if (rounded <= 0m || rounded > MaxAmount)
            throw new DomainValidationException(code, $"{label} must be positive and within numeric(18,2).");
        return rounded;
    }

    private static decimal ValidateExact2dpPositiveAmount(decimal amount, string code, string label)
    {
        if (decimal.Round(amount, 2) != amount)
            throw new DomainValidationException(code, $"{label} must have at most 2 decimal places.");
        if (amount <= 0m || amount > MaxAmount)
            throw new DomainValidationException(code, $"{label} must be positive and within numeric(18,2).");
        return amount;
    }
}
