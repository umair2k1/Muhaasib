using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Cash;

/// <summary>
/// Strictly append-only internal transfer between two business-controlled accounts (requirements §12.2, invariant 4).
/// Never treated as revenue or expense. Reversals are recorded as new linked transfer rows referencing
/// <see cref="ReversalOfTransferId"/>.
/// </summary>
public class InternalTransfer
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string TransferNumber { get; private set; } = default!;
    public Guid FromAccountId { get; private set; }
    public Guid ToAccountId { get; private set; }
    public Guid? FromBranchId { get; private set; }
    public Guid? ToBranchId { get; private set; }
    public decimal Amount { get; private set; }
    public DateOnly TransferDate { get; private set; }
    public string? Reference { get; private set; }
    public string? Notes { get; private set; }
    public Guid? ReversalOfTransferId { get; private set; }
    public string? ReversalReason { get; private set; }
    public Guid RecordedByUserId { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public string? IdempotencyKey { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private InternalTransfer() { }

    public static InternalTransfer Create(
        Guid tenantId,
        string transferNumber,
        Guid fromAccountId,
        Guid? fromBranchId,
        Guid toAccountId,
        Guid? toBranchId,
        decimal amount,
        DateOnly transferDate,
        Guid recordedByUserId,
        DateTimeOffset createdAt,
        string? reference = null,
        string? notes = null,
        string? deviceId = null,
        string? operationId = null,
        string? idempotencyKey = null)
    {
        return Build(
            Guid.NewGuid(),
            tenantId,
            transferNumber,
            fromAccountId,
            fromBranchId,
            toAccountId,
            toBranchId,
            amount,
            transferDate,
            reference,
            notes,
            reversalOfTransferId: null,
            reversalReason: null,
            recordedByUserId,
            deviceId,
            operationId,
            idempotencyKey,
            createdAt);
    }

    public static InternalTransfer CreateReversal(
        InternalTransfer original,
        string reversalTransferNumber,
        DateOnly reversalDate,
        string reason,
        Guid ownerUserId,
        DateTimeOffset createdAt,
        string? deviceId = null,
        string? operationId = null,
        string? idempotencyKey = null)
    {
        ArgumentNullException.ThrowIfNull(original);

        if (original.ReversalOfTransferId.HasValue)
        {
            throw new DomainValidationException(
                "cannot_reverse_reversal_transfer",
                "A reversal internal transfer cannot itself be reversed.");
        }

        var normalizedReason = FinancialAccount.NormalizeOptional(reason, CashLimits.MaxReasonLength, "invalid_reversal_reason", "Reversal reason");
        if (string.IsNullOrWhiteSpace(normalizedReason))
            throw new DomainValidationException("reversal_reason_required", "A reason is required to reverse an internal transfer.");

        return Build(
            Guid.NewGuid(),
            original.TenantId,
            reversalTransferNumber,
            fromAccountId: original.ToAccountId,
            fromBranchId: original.ToBranchId,
            toAccountId: original.FromAccountId,
            toBranchId: original.FromBranchId,
            amount: original.Amount,
            transferDate: reversalDate,
            reference: original.TransferNumber,
            notes: $"Reversal of {original.TransferNumber}",
            reversalOfTransferId: original.Id,
            reversalReason: normalizedReason,
            recordedByUserId: ownerUserId,
            deviceId: deviceId,
            operationId: operationId,
            idempotencyKey: idempotencyKey,
            createdAt: createdAt);
    }

    public static InternalTransfer Rehydrate(
        Guid id,
        Guid tenantId,
        string transferNumber,
        Guid fromAccountId,
        Guid? fromBranchId,
        Guid toAccountId,
        Guid? toBranchId,
        decimal amount,
        DateOnly transferDate,
        string? reference,
        string? notes,
        Guid? reversalOfTransferId,
        string? reversalReason,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        string? idempotencyKey,
        DateTimeOffset createdAt)
    {
        return Build(
            id,
            tenantId,
            transferNumber,
            fromAccountId,
            fromBranchId,
            toAccountId,
            toBranchId,
            amount,
            transferDate,
            reference,
            notes,
            reversalOfTransferId,
            reversalReason,
            recordedByUserId,
            deviceId,
            operationId,
            idempotencyKey,
            createdAt);
    }

    private static InternalTransfer Build(
        Guid id,
        Guid tenantId,
        string transferNumber,
        Guid fromAccountId,
        Guid? fromBranchId,
        Guid toAccountId,
        Guid? toBranchId,
        decimal amount,
        DateOnly transferDate,
        string? reference,
        string? notes,
        Guid? reversalOfTransferId,
        string? reversalReason,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        string? idempotencyKey,
        DateTimeOffset createdAt)
    {
        if (id == Guid.Empty)
            throw new DomainValidationException("invalid_internal_transfer", "Transfer ID cannot be empty.");
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (fromAccountId == Guid.Empty || toAccountId == Guid.Empty)
            throw new DomainValidationException("invalid_financial_account_id", "Source and destination account IDs are required.");
        if (fromAccountId == toAccountId)
            throw new DomainValidationException("internal_transfer_same_account", "Source and destination accounts must be different.");
        if (recordedByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "Recorded-by user ID is required.");
        if (transferDate == default)
            throw new DomainValidationException("invalid_transfer_date", "Transfer date is required.");
        if (decimal.Round(amount, 2) != amount || amount <= 0m || amount > CashLimits.MaxAmount)
            throw new DomainValidationException("invalid_transfer_amount", "Transfer amount must be positive with at most 2 decimal places.");

        var normalizedNumber = FinancialAccount.NormalizeOptional(
            transferNumber, CashLimits.MaxTransferNumberLength, "invalid_internal_transfer", "Transfer number")
            ?? throw new DomainValidationException("invalid_internal_transfer", "Transfer number is required.");

        if (reversalOfTransferId == Guid.Empty || reversalOfTransferId == id)
            throw new DomainValidationException("invalid_internal_transfer", "Invalid reversal source transfer ID.");

        return new InternalTransfer
        {
            Id = id,
            TenantId = tenantId,
            TransferNumber = normalizedNumber,
            FromAccountId = fromAccountId,
            ToAccountId = toAccountId,
            FromBranchId = fromBranchId,
            ToBranchId = toBranchId,
            Amount = amount,
            TransferDate = transferDate,
            Reference = FinancialAccount.NormalizeOptional(reference, CashLimits.MaxReferenceLength, "invalid_cash_reference", "Reference"),
            Notes = FinancialAccount.NormalizeOptional(notes, CashLimits.MaxNotesLength, "invalid_cash_notes", "Notes"),
            ReversalOfTransferId = reversalOfTransferId,
            ReversalReason = FinancialAccount.NormalizeOptional(reversalReason, CashLimits.MaxReasonLength, "invalid_reversal_reason", "Reversal reason"),
            RecordedByUserId = recordedByUserId,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            IdempotencyKey = AttributionNormalizer.Normalize(idempotencyKey),
            CreatedAt = createdAt
        };
    }
}
