using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.OpeningBalances;

/// <summary>
/// Individual parsed row inside an <see cref="OpeningBalanceBatch"/>. Captures validation errors,
/// duplicate flags, normalized payload, and the sub-ledger reference created once committed.
/// </summary>
public class OpeningBalanceStagedLine
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BatchId { get; private set; }
    public int LineNumber { get; private set; }
    public string? ExternalRef { get; private set; }
    public string? EntityKey { get; private set; }
    public decimal Amount { get; private set; }
    public int? Quantity { get; private set; }
    public decimal? UnitCost { get; private set; }
    public string NormalizedDataJson { get; private set; } = "{}";
    public bool IsValid { get; private set; }
    public bool IsDuplicate { get; private set; }
    public string ValidationErrorsJson { get; private set; } = "[]";
    public string? PostedRefType { get; private set; }
    public string? PostedRefId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private OpeningBalanceStagedLine() { }

    public static OpeningBalanceStagedLine Create(
        Guid tenantId,
        Guid batchId,
        int lineNumber,
        string? externalRef,
        string? entityKey,
        decimal amount,
        int? quantity,
        decimal? unitCost,
        string normalizedDataJson,
        bool isValid,
        bool isDuplicate,
        string validationErrorsJson,
        DateTimeOffset now)
    {
        return Build(
            Guid.NewGuid(), tenantId, batchId, lineNumber, externalRef, entityKey,
            amount, quantity, unitCost, normalizedDataJson, isValid, isDuplicate,
            validationErrorsJson, postedRefType: null, postedRefId: null, now);
    }

    public static OpeningBalanceStagedLine Rehydrate(
        Guid id,
        Guid tenantId,
        Guid batchId,
        int lineNumber,
        string? externalRef,
        string? entityKey,
        decimal amount,
        int? quantity,
        decimal? unitCost,
        string normalizedDataJson,
        bool isValid,
        bool isDuplicate,
        string validationErrorsJson,
        string? postedRefType,
        string? postedRefId,
        DateTimeOffset createdAt)
    {
        return Build(
            id, tenantId, batchId, lineNumber, externalRef, entityKey,
            amount, quantity, unitCost, normalizedDataJson, isValid, isDuplicate,
            validationErrorsJson, postedRefType, postedRefId, createdAt);
    }

    public void MarkPosted(string refType, string refId)
    {
        PostedRefType = OpeningBalanceText.NormalizeOptional(refType, 64, "invalid_opening_balance_ref", "PostedRefType");
        PostedRefId = OpeningBalanceText.NormalizeOptional(refId, OpeningBalanceLimits.MaxRefLength, "invalid_opening_balance_ref", "PostedRefId");
    }

    private static OpeningBalanceStagedLine Build(
        Guid id,
        Guid tenantId,
        Guid batchId,
        int lineNumber,
        string? externalRef,
        string? entityKey,
        decimal amount,
        int? quantity,
        decimal? unitCost,
        string normalizedDataJson,
        bool isValid,
        bool isDuplicate,
        string validationErrorsJson,
        string? postedRefType,
        string? postedRefId,
        DateTimeOffset createdAt)
    {
        if (id == Guid.Empty)
            throw new DomainValidationException("invalid_opening_balance_line", "Line ID is required.");
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (batchId == Guid.Empty)
            throw new DomainValidationException("invalid_opening_balance_batch", "Batch ID is required.");
        if (lineNumber <= 0)
            throw new DomainValidationException("invalid_opening_balance_line", "Line number must be positive.");
        if (amount < 0m || amount > OpeningBalanceLimits.MaxAmount || decimal.Round(amount, 2) != amount)
            throw new DomainValidationException("invalid_opening_balance_amount", "Line amount must be non-negative with at most 2 decimal places.");
        if (quantity.HasValue && quantity.Value < 0)
            throw new DomainValidationException("invalid_quantity", "Quantity cannot be negative.");
        if (unitCost.HasValue && (unitCost.Value < 0m || unitCost.Value > OpeningBalanceLimits.MaxAmount || decimal.Round(unitCost.Value, 2) != unitCost.Value))
            throw new DomainValidationException("invalid_cost", "Unit cost must be non-negative with at most 2 decimal places.");

        return new OpeningBalanceStagedLine
        {
            Id = id,
            TenantId = tenantId,
            BatchId = batchId,
            LineNumber = lineNumber,
            ExternalRef = OpeningBalanceText.NormalizeOptional(externalRef, OpeningBalanceLimits.MaxRefLength, "invalid_opening_balance_ref", "ExternalRef"),
            EntityKey = OpeningBalanceText.NormalizeOptional(entityKey, OpeningBalanceLimits.MaxEntityKeyLength, "invalid_opening_balance_line", "EntityKey"),
            Amount = Money.Round2(amount),
            Quantity = quantity,
            UnitCost = unitCost.HasValue ? Money.Round2(unitCost.Value) : null,
            NormalizedDataJson = string.IsNullOrWhiteSpace(normalizedDataJson) ? "{}" : normalizedDataJson,
            IsValid = isValid,
            IsDuplicate = isDuplicate,
            ValidationErrorsJson = string.IsNullOrWhiteSpace(validationErrorsJson) ? "[]" : validationErrorsJson,
            PostedRefType = OpeningBalanceText.NormalizeOptional(postedRefType, 64, "invalid_opening_balance_ref", "PostedRefType"),
            PostedRefId = OpeningBalanceText.NormalizeOptional(postedRefId, OpeningBalanceLimits.MaxRefLength, "invalid_opening_balance_ref", "PostedRefId"),
            CreatedAt = createdAt
        };
    }
}
