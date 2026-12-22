using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Wasooli;

/// <summary>
/// Append-only ledger tracking physical cash held by each collection worker separately from shop cash.
/// Debit increases worker cash-in-hand (collection received); Credit reduces it (verified deposit handed to shop).
/// </summary>
public class WorkerCashLedgerEntry
{
    public const decimal MaxAmount = 9_999_999_999_999_999.99m;

    public long Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid WorkerUserId { get; private set; }
    public Guid BranchId { get; private set; }
    public string EntryType { get; private set; } = default!;
    public decimal Debit { get; private set; }
    public decimal Credit { get; private set; }
    public DateOnly EntryDate { get; private set; }
    public Guid? CollectionId { get; private set; }
    public Guid? DepositId { get; private set; }
    public string RefId { get; private set; } = default!;
    public Guid RecordedByUserId { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private WorkerCashLedgerEntry() { }

    public static WorkerCashLedgerEntry CreateOpeningBalance(
        Guid tenantId,
        Guid workerUserId,
        Guid branchId,
        decimal amount,
        DateOnly entryDate,
        string refId,
        Guid recordedByUserId,
        DateTimeOffset createdAt,
        string? deviceId = null,
        string? operationId = null)
    {
        if (string.IsNullOrWhiteSpace(refId))
            throw new DomainValidationException("invalid_opening_balance_ref", "Reference ID is required for worker opening cash.");

        var normalizedAmount = Validate(tenantId, workerUserId, branchId, recordedByUserId, amount);

        return new WorkerCashLedgerEntry
        {
            TenantId = tenantId,
            WorkerUserId = workerUserId,
            BranchId = branchId,
            EntryType = WorkerCashLedgerEntryType.OpeningBalance,
            Debit = normalizedAmount,
            Credit = 0m,
            EntryDate = entryDate,
            CollectionId = null,
            DepositId = null,
            RefId = refId.Trim(),
            RecordedByUserId = recordedByUserId,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            CreatedAt = createdAt
        };
    }

    public static WorkerCashLedgerEntry CreateDebit(
        Guid tenantId,
        Guid workerUserId,
        Guid branchId,
        string entryType,
        decimal amount,
        DateOnly entryDate,
        Guid collectionId,
        Guid recordedByUserId,
        DateTimeOffset createdAt,
        string? deviceId = null,
        string? operationId = null)
    {
        if (entryType is not (WorkerCashLedgerEntryType.CollectionDeclared or WorkerCashLedgerEntryType.OwnerDirectEntryIn))
            throw new DomainValidationException("invalid_ledger_entry_type", $"Entry type '{entryType}' cannot post a debit.");
        if (collectionId == Guid.Empty)
            throw new DomainValidationException("invalid_wasooli_collection_id", "Collection ID is required for cash-in ledger entries.");

        var normalizedAmount = Validate(tenantId, workerUserId, branchId, recordedByUserId, amount);

        return new WorkerCashLedgerEntry
        {
            TenantId = tenantId,
            WorkerUserId = workerUserId,
            BranchId = branchId,
            EntryType = entryType,
            Debit = normalizedAmount,
            Credit = 0m,
            EntryDate = entryDate,
            CollectionId = collectionId,
            DepositId = null,
            RefId = collectionId.ToString(),
            RecordedByUserId = recordedByUserId,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            CreatedAt = createdAt
        };
    }

    public static WorkerCashLedgerEntry CreateCredit(
        Guid tenantId,
        Guid workerUserId,
        Guid branchId,
        string entryType,
        decimal amount,
        DateOnly entryDate,
        Guid depositId,
        Guid recordedByUserId,
        DateTimeOffset createdAt,
        string? deviceId = null,
        string? operationId = null)
    {
        if (entryType is not (WorkerCashLedgerEntryType.DepositVerified or WorkerCashLedgerEntryType.OwnerDirectDepositOut))
            throw new DomainValidationException("invalid_ledger_entry_type", $"Entry type '{entryType}' cannot post a credit.");
        if (depositId == Guid.Empty)
            throw new DomainValidationException("invalid_wasooli_deposit_id", "Deposit ID is required for cash-out ledger entries.");

        var normalizedAmount = Validate(tenantId, workerUserId, branchId, recordedByUserId, amount);

        return new WorkerCashLedgerEntry
        {
            TenantId = tenantId,
            WorkerUserId = workerUserId,
            BranchId = branchId,
            EntryType = entryType,
            Debit = 0m,
            Credit = normalizedAmount,
            EntryDate = entryDate,
            CollectionId = null,
            DepositId = depositId,
            RefId = depositId.ToString(),
            RecordedByUserId = recordedByUserId,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            CreatedAt = createdAt
        };
    }

    public static WorkerCashLedgerEntry Rehydrate(
        long id,
        Guid tenantId,
        Guid workerUserId,
        Guid branchId,
        string entryType,
        decimal debit,
        decimal credit,
        DateOnly entryDate,
        Guid? collectionId,
        Guid? depositId,
        string refId,
        Guid recordedByUserId,
        DateTimeOffset createdAt,
        string? deviceId = null,
        string? operationId = null)
    {
        if (!WorkerCashLedgerEntryType.All.Contains(entryType))
            throw new DomainValidationException("invalid_ledger_entry_type", $"Unknown entry type '{entryType}'.");
        if (decimal.Round(debit, 2) != debit || decimal.Round(credit, 2) != credit)
            throw new DomainValidationException("invalid_amount", "Ledger amounts must have at most 2 decimal places.");
        if (debit < 0m || credit < 0m || debit > MaxAmount || credit > MaxAmount)
            throw new DomainValidationException("invalid_amount", "Ledger amounts must be non-negative and within numeric(18,2).");
        if ((debit > 0m && credit > 0m) || (debit == 0m && credit == 0m))
            throw new DomainValidationException("invalid_amount", "Ledger entry must have exactly one positive side (debit or credit).");
        if (entryType == WorkerCashLedgerEntryType.OpeningBalance)
        {
            if (debit == 0m || collectionId.HasValue || depositId.HasValue)
                throw new DomainValidationException("invalid_ledger_entry_type", "OpeningBalance requires a positive debit without CollectionId or DepositId.");
        }
        else
        {
            var isDebitType = entryType is WorkerCashLedgerEntryType.CollectionDeclared or WorkerCashLedgerEntryType.OwnerDirectEntryIn;
            if (isDebitType && (debit == 0m || !collectionId.HasValue || collectionId.Value == Guid.Empty || depositId.HasValue))
                throw new DomainValidationException("invalid_ledger_entry_type", $"Debit entry type '{entryType}' requires a positive debit and CollectionId without DepositId.");
            if (!isDebitType && (credit == 0m || !depositId.HasValue || depositId.Value == Guid.Empty || collectionId.HasValue))
                throw new DomainValidationException("invalid_ledger_entry_type", $"Credit entry type '{entryType}' requires a positive credit and DepositId without CollectionId.");
        }

        return new WorkerCashLedgerEntry
        {
            Id = id,
            TenantId = tenantId,
            WorkerUserId = workerUserId,
            BranchId = branchId,
            EntryType = entryType,
            Debit = debit,
            Credit = credit,
            EntryDate = entryDate,
            CollectionId = collectionId,
            DepositId = depositId,
            RefId = refId,
            RecordedByUserId = recordedByUserId,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            CreatedAt = createdAt
        };
    }

    private static decimal Validate(Guid tenantId, Guid workerUserId, Guid branchId, Guid recordedByUserId, decimal amount)
    {
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (workerUserId == Guid.Empty)
            throw new DomainValidationException("invalid_worker_user_id", "Worker user ID is required.");
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Branch ID is required.");
        if (recordedByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "Recorded-by user ID is required.");

        var rounded = Money.Round2(amount);
        if (rounded <= 0m || rounded > MaxAmount)
            throw new DomainValidationException("invalid_amount", "Ledger amount must be positive and within numeric(18,2).");
        return rounded;
    }
}
