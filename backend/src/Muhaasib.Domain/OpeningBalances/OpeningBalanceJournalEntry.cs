using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.OpeningBalances;

/// <summary>
/// Strictly append-only double-entry journal record for opening-balance migrations (req §13).
/// Every asset or liability posted during onboarding is paired with an equal and opposite entry
/// against <see cref="OpeningBalanceEquityAccount.Code"/> so the migration trial balance always ties out.
/// </summary>
public class OpeningBalanceJournalEntry
{
    public long Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid SessionId { get; private set; }
    public Guid BatchId { get; private set; }
    public string Category { get; private set; } = default!;
    public string AccountCode { get; private set; } = default!;
    public string AccountName { get; private set; } = default!;
    public string AccountSide { get; private set; } = default!;
    public decimal Debit { get; private set; }
    public decimal Credit { get; private set; }
    public DateOnly EntryDate { get; private set; }
    public string SubLedgerType { get; private set; } = default!;
    public string SubLedgerRefId { get; private set; } = default!;
    public Guid? EntityId { get; private set; }
    public Guid? BranchId { get; private set; }
    public string? Notes { get; private set; }
    public Guid RecordedByUserId { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private OpeningBalanceJournalEntry() { }

    /// <summary>
    /// Creates a balanced double-entry pair:
    /// <list type="bullet">
    ///   <item>Asset category: DR Asset account / CR Opening Balance Equity.</item>
    ///   <item>Liability category: DR Opening Balance Equity / CR Liability account.</item>
    /// </list>
    /// </summary>
    public static (OpeningBalanceJournalEntry SubLedgerSide, OpeningBalanceJournalEntry EquitySide)
        CreateBalancedPair(
            Guid tenantId,
            Guid sessionId,
            Guid batchId,
            string category,
            decimal amount,
            DateOnly entryDate,
            string subLedgerType,
            string subLedgerRefId,
            Guid? entityId,
            Guid? branchId,
            string? notes,
            Guid recordedByUserId,
            string? deviceId,
            string? operationId,
            DateTimeOffset createdAt)
    {
        var canonicalCategory = OpeningBalanceCategory.NormalizeOrThrow(category);
        var (accountCode, accountName, side) = OpeningBalanceCategory.GetControlAccount(canonicalCategory);
        var validatedAmount = RequirePositive2dp(amount);

        var isAsset = side == OpeningBalanceAccountSide.Asset;
        var subLedgerEntry = Build(
            0, tenantId, sessionId, batchId, canonicalCategory,
            accountCode, accountName, side,
            debit: isAsset ? validatedAmount : 0m,
            credit: isAsset ? 0m : validatedAmount,
            entryDate, subLedgerType, subLedgerRefId, entityId, branchId, notes,
            recordedByUserId, deviceId, operationId, createdAt);

        var equityEntry = Build(
            0, tenantId, sessionId, batchId, canonicalCategory,
            OpeningBalanceEquityAccount.Code, OpeningBalanceEquityAccount.Name, OpeningBalanceAccountSide.Equity,
            debit: isAsset ? 0m : validatedAmount,
            credit: isAsset ? validatedAmount : 0m,
            entryDate, subLedgerType, subLedgerRefId, entityId, branchId, notes,
            recordedByUserId, deviceId, operationId, createdAt);

        return (subLedgerEntry, equityEntry);
    }

    public static OpeningBalanceJournalEntry Rehydrate(
        long id,
        Guid tenantId,
        Guid sessionId,
        Guid batchId,
        string category,
        string accountCode,
        string accountName,
        string accountSide,
        decimal debit,
        decimal credit,
        DateOnly entryDate,
        string subLedgerType,
        string subLedgerRefId,
        Guid? entityId,
        Guid? branchId,
        string? notes,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        return Build(
            id, tenantId, sessionId, batchId, category, accountCode, accountName, accountSide,
            debit, credit, entryDate, subLedgerType, subLedgerRefId, entityId, branchId,
            notes, recordedByUserId, deviceId, operationId, createdAt);
    }

    private static OpeningBalanceJournalEntry Build(
        long id,
        Guid tenantId,
        Guid sessionId,
        Guid batchId,
        string category,
        string accountCode,
        string accountName,
        string accountSide,
        decimal debit,
        decimal credit,
        DateOnly entryDate,
        string subLedgerType,
        string subLedgerRefId,
        Guid? entityId,
        Guid? branchId,
        string? notes,
        Guid recordedByUserId,
        string? deviceId,
        string? operationId,
        DateTimeOffset createdAt)
    {
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (sessionId == Guid.Empty)
            throw new DomainValidationException("invalid_opening_balance_session", "Session ID is required.");
        if (batchId == Guid.Empty)
            throw new DomainValidationException("invalid_opening_balance_batch", "Batch ID is required.");
        if (recordedByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "Recorded-by user ID is required.");
        if (entryDate == default)
            throw new DomainValidationException("invalid_entry_date", "Entry date is required.");

        var canonicalCategory = OpeningBalanceCategory.NormalizeOrThrow(category);
        if (!OpeningBalanceAccountSide.TryNormalize(accountSide, out var canonicalSide))
            throw new DomainValidationException("invalid_opening_balance_journal", $"Unknown account side '{accountSide}'.");

        if (decimal.Round(debit, 2) != debit || decimal.Round(credit, 2) != credit)
            throw new DomainValidationException("invalid_opening_balance_amount", "Amounts must have at most 2 decimal places.");
        if (debit < 0m || credit < 0m || debit > OpeningBalanceLimits.MaxAmount || credit > OpeningBalanceLimits.MaxAmount)
            throw new DomainValidationException("invalid_opening_balance_amount", "Amounts must be non-negative and within numeric(18,2).");
        if ((debit > 0m && credit > 0m) || (debit == 0m && credit == 0m))
            throw new DomainValidationException("invalid_opening_balance_amount", "Exactly one of Debit or Credit must be positive.");

        var normalizedCode = OpeningBalanceText.NormalizeOptional(accountCode, OpeningBalanceLimits.MaxAccountCodeLength, "invalid_opening_balance_journal", "AccountCode")
            ?? throw new DomainValidationException("invalid_opening_balance_journal", "AccountCode is required.");
        var normalizedName = OpeningBalanceText.NormalizeOptional(accountName, OpeningBalanceLimits.MaxAccountNameLength, "invalid_opening_balance_journal", "AccountName")
            ?? throw new DomainValidationException("invalid_opening_balance_journal", "AccountName is required.");
        var normalizedSubType = OpeningBalanceText.NormalizeOptional(subLedgerType, 64, "invalid_opening_balance_journal", "SubLedgerType")
            ?? throw new DomainValidationException("invalid_opening_balance_journal", "SubLedgerType is required.");
        var normalizedSubRef = OpeningBalanceText.NormalizeOptional(subLedgerRefId, OpeningBalanceLimits.MaxRefLength, "invalid_opening_balance_journal", "SubLedgerRefId")
            ?? throw new DomainValidationException("invalid_opening_balance_journal", "SubLedgerRefId is required.");

        return new OpeningBalanceJournalEntry
        {
            Id = id,
            TenantId = tenantId,
            SessionId = sessionId,
            BatchId = batchId,
            Category = canonicalCategory,
            AccountCode = normalizedCode,
            AccountName = normalizedName,
            AccountSide = canonicalSide,
            Debit = debit,
            Credit = credit,
            EntryDate = entryDate,
            SubLedgerType = normalizedSubType,
            SubLedgerRefId = normalizedSubRef,
            EntityId = entityId,
            BranchId = branchId,
            Notes = OpeningBalanceText.NormalizeOptional(notes, OpeningBalanceLimits.MaxNotesLength, "invalid_opening_balance_notes", "Notes"),
            RecordedByUserId = recordedByUserId,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            CreatedAt = createdAt
        };
    }

    private static decimal RequirePositive2dp(decimal amount)
    {
        if (decimal.Round(amount, 2) != amount)
            throw new DomainValidationException("invalid_opening_balance_amount", "Amount must have at most 2 decimal places.");
        var rounded = Money.Round2(amount);
        if (rounded <= 0m || rounded > OpeningBalanceLimits.MaxAmount)
            throw new DomainValidationException("invalid_opening_balance_amount", "Amount must be positive and within numeric(18,2).");
        return rounded;
    }
}
