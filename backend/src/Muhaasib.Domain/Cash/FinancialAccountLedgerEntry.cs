using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Cash;

/// <summary>
/// Strictly append-only ledger entry for business-controlled asset and clearing accounts.
/// Asset/clearing normal balance convention: Debit increases balance, Credit decreases balance.
/// Internal transfers always post balanced pairs (SUM(Debit) == SUM(Credit)) with zero P&amp;L impact.
/// </summary>
public class FinancialAccountLedgerEntry
{
    public long Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid? BranchId { get; private set; }
    public string EntryType { get; private set; } = default!;
    public decimal Debit { get; private set; }
    public decimal Credit { get; private set; }
    public DateOnly EntryDate { get; private set; }
    public Guid? TransferId { get; private set; }
    public string RefType { get; private set; } = default!;
    public string RefId { get; private set; } = default!;
    public string? Notes { get; private set; }
    public Guid RecordedByUserId { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private FinancialAccountLedgerEntry() { }

    /// <summary>
    /// Creates a balanced double-sided ledger pair for an internal transfer:
    /// source account receives a Credit (decrease) and destination account receives an equal Debit (increase).
    /// </summary>
    public static (FinancialAccountLedgerEntry OutEntry, FinancialAccountLedgerEntry InEntry)
        CreateInternalTransferPair(
            Guid tenantId,
            Guid transferId,
            Guid fromAccountId,
            Guid? fromBranchId,
            Guid toAccountId,
            Guid? toBranchId,
            decimal amount,
            DateOnly entryDate,
            string? notes,
            Guid recordedByUserId,
            string? deviceId,
            string? operationId,
            DateTimeOffset createdAt)
    {
        if (transferId == Guid.Empty)
            throw new DomainValidationException("invalid_internal_transfer", "Transfer ID is required.");
        if (fromAccountId == Guid.Empty || toAccountId == Guid.Empty)
            throw new DomainValidationException("invalid_financial_account_id", "Source and destination account IDs are required.");
        if (fromAccountId == toAccountId)
            throw new DomainValidationException("internal_transfer_same_account", "Source and destination accounts must be different.");

        var validatedAmount = RequireExact2dpPositive(amount, "invalid_transfer_amount", "Transfer amount");
        var refId = transferId.ToString();

        var outEntry = Build(
            0, tenantId, fromAccountId, fromBranchId,
            FinancialAccountLedgerEntryType.TransferOut, 0m, validatedAmount, entryDate,
            transferId, "InternalTransfer", refId, notes,
            recordedByUserId, deviceId, operationId, createdAt);

        var inEntry = Build(
            0, tenantId, toAccountId, toBranchId,
            FinancialAccountLedgerEntryType.TransferIn, validatedAmount, 0m, entryDate,
            transferId, "InternalTransfer", refId, notes,
            recordedByUserId, deviceId, operationId, createdAt);

        return (outEntry, inEntry);
    }

    /// <summary>
    /// Creates a balanced reversing ledger pair linked to a reversal <see cref="InternalTransfer"/>.
    /// The reversal transfer swaps source and destination relative to the original transfer.
    /// </summary>
    public static (FinancialAccountLedgerEntry OutEntry, FinancialAccountLedgerEntry InEntry)
        CreateInternalTransferReversalPair(
            Guid tenantId,
            Guid reversalTransferId,
            Guid fromAccountId,
            Guid? fromBranchId,
            Guid toAccountId,
            Guid? toBranchId,
            decimal amount,
            DateOnly entryDate,
            string? notes,
            Guid recordedByUserId,
            string? deviceId,
            string? operationId,
            DateTimeOffset createdAt)
    {
        if (reversalTransferId == Guid.Empty)
            throw new DomainValidationException("invalid_internal_transfer", "Reversal transfer ID is required.");
        if (fromAccountId == Guid.Empty || toAccountId == Guid.Empty)
            throw new DomainValidationException("invalid_financial_account_id", "Source and destination account IDs are required.");
        if (fromAccountId == toAccountId)
            throw new DomainValidationException("internal_transfer_same_account", "Source and destination accounts must be different.");

        var validatedAmount = RequireExact2dpPositive(amount, "invalid_transfer_amount", "Transfer reversal amount");
        var refId = reversalTransferId.ToString();

        var outEntry = Build(
            0, tenantId, fromAccountId, fromBranchId,
            FinancialAccountLedgerEntryType.TransferReversalOut, 0m, validatedAmount, entryDate,
            reversalTransferId, "InternalTransferReversal", refId, notes,
            recordedByUserId, deviceId, operationId, createdAt);

        var inEntry = Build(
            0, tenantId, toAccountId, toBranchId,
            FinancialAccountLedgerEntryType.TransferReversalIn, validatedAmount, 0m, entryDate,
            reversalTransferId, "InternalTransferReversal", refId, notes,
            recordedByUserId, deviceId, operationId, createdAt);

        return (outEntry, inEntry);
    }

    public static FinancialAccountLedgerEntry CreateSingle(
        Guid tenantId,
        Guid accountId,
        Guid? branchId,
        string entryType,
        decimal amount,
        DateOnly entryDate,
        string refType,
        string refId,
        string? notes,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt,
        Guid? transferId = null)
    {
        if (!FinancialAccountLedgerEntryType.TryNormalize(entryType, out var canonicalType))
            throw new DomainValidationException("invalid_financial_ledger_entry_type", $"Unknown financial ledger entry type '{entryType}'.");

        var validatedAmount = RequireExact2dpPositive(amount, "invalid_amount", "Ledger entry amount");
        var (debit, credit) = FinancialAccountLedgerEntryType.DebitTypes.Contains(canonicalType)
            ? (validatedAmount, 0m)
            : (0m, validatedAmount);

        return Build(
            0, tenantId, accountId, branchId,
            canonicalType, debit, credit, entryDate,
            transferId, refType, refId, notes,
            recordedByUserId, deviceId, operationId, createdAt);
    }

    public static FinancialAccountLedgerEntry Rehydrate(
        long id,
        Guid tenantId,
        Guid accountId,
        Guid? branchId,
        string entryType,
        decimal debit,
        decimal credit,
        DateOnly entryDate,
        Guid? transferId,
        string refType,
        string refId,
        string? notes,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        return Build(
            id, tenantId, accountId, branchId,
            entryType, debit, credit, entryDate,
            transferId, refType, refId, notes,
            recordedByUserId, deviceId, operationId, createdAt);
    }

    private static FinancialAccountLedgerEntry Build(
        long id,
        Guid tenantId,
        Guid accountId,
        Guid? branchId,
        string entryType,
        decimal debit,
        decimal credit,
        DateOnly entryDate,
        Guid? transferId,
        string refType,
        string refId,
        string? notes,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (accountId == Guid.Empty)
            throw new DomainValidationException("invalid_financial_account_id", "Financial account ID is required.");
        if (recordedByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "Recorded-by user ID is required.");
        if (entryDate == default)
            throw new DomainValidationException("invalid_entry_date", "Entry date is required.");
        if (!FinancialAccountLedgerEntryType.TryNormalize(entryType, out var canonicalType))
            throw new DomainValidationException("invalid_financial_ledger_entry_type", $"Unknown financial ledger entry type '{entryType}'.");

        if (decimal.Round(debit, 2) != debit || decimal.Round(credit, 2) != credit)
            throw new DomainValidationException("invalid_amount", "Ledger amounts must have at most 2 decimal places.");
        if (debit < 0m || credit < 0m || debit > CashLimits.MaxAmount || credit > CashLimits.MaxAmount)
            throw new DomainValidationException("invalid_amount", "Ledger amounts must be non-negative and within numeric(18,2).");
        if ((debit > 0m && credit > 0m) || (debit == 0m && credit == 0m))
            throw new DomainValidationException("invalid_amount", "Exactly one of Debit or Credit must be positive.");

        if (FinancialAccountLedgerEntryType.DebitTypes.Contains(canonicalType) && debit <= 0m)
            throw new DomainValidationException("invalid_financial_ledger_entry_direction", $"Entry type '{canonicalType}' must post a debit.");
        if (FinancialAccountLedgerEntryType.CreditTypes.Contains(canonicalType) && credit <= 0m)
            throw new DomainValidationException("invalid_financial_ledger_entry_direction", $"Entry type '{canonicalType}' must post a credit.");

        var normalizedRefType = FinancialAccount.NormalizeOptional(refType, 64, "invalid_financial_ledger_entry", "RefType")
            ?? throw new DomainValidationException("invalid_financial_ledger_entry", "RefType is required.");
        var normalizedRefId = FinancialAccount.NormalizeOptional(refId, 128, "invalid_financial_ledger_entry", "RefId")
            ?? throw new DomainValidationException("invalid_financial_ledger_entry", "RefId is required.");

        return new FinancialAccountLedgerEntry
        {
            Id = id,
            TenantId = tenantId,
            AccountId = accountId,
            BranchId = branchId,
            EntryType = canonicalType,
            Debit = debit,
            Credit = credit,
            EntryDate = entryDate,
            TransferId = transferId,
            RefType = normalizedRefType,
            RefId = normalizedRefId,
            Notes = FinancialAccount.NormalizeOptional(notes, CashLimits.MaxNotesLength, "invalid_cash_notes", "Notes"),
            RecordedByUserId = recordedByUserId,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            CreatedAt = createdAt
        };
    }

    private static decimal RequireExact2dpPositive(decimal amount, string code, string label)
    {
        var rounded = Money.Round2(amount);
        if (decimal.Round(amount, 2) != amount)
            throw new DomainValidationException(code, $"{label} must have at most 2 decimal places.");
        if (rounded <= 0m || rounded > CashLimits.MaxAmount)
            throw new DomainValidationException(code, $"{label} must be positive and within numeric(18,2).");
        return rounded;
    }
}
