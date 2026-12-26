using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Customers;

public static class CustomerUdhaariType
{
    public const string UnitemizedCredit = "UnitemizedCredit";
    public const string CashGiven = "CashGiven";

    public static readonly IReadOnlyList<string> Ordered = new[]
    {
        UnitemizedCredit,
        CashGiven
    };

    public static readonly IReadOnlySet<string> All =
        new HashSet<string>(Ordered, StringComparer.OrdinalIgnoreCase);

    public static string Normalize(string? rawType)
    {
        if (string.IsNullOrWhiteSpace(rawType))
        {
            throw new DomainValidationException(
                "invalid_udhaari_type",
                "Udhaari type is required. Allowed values: UnitemizedCredit, CashGiven.");
        }

        var trimmed = rawType.Trim();
        foreach (var item in Ordered)
        {
            if (string.Equals(item, trimmed, StringComparison.OrdinalIgnoreCase))
                return item;
        }

        throw new DomainValidationException(
            "invalid_udhaari_type",
            $"Unknown udhaari type '{rawType}'. Allowed values: UnitemizedCredit, CashGiven.");
    }
}

/// <summary>
/// Immutable append-only standalone customer udhaari entry (issue #123).
/// Separate from POS tax invoices and one-time opening balances: never generates GST turnover,
/// sales revenue, or inventory deduction. Allocated amount and reversal state are computed
/// authoritatively from <see cref="CustomerPaymentAllocation"/>,
/// <see cref="CustomerPaymentAllocationReversal"/>, and <see cref="CustomerUdhaariReversal"/>
/// so this row requires no UPDATE grants in PostgreSQL.
/// </summary>
public class CustomerUdhaari
{
    public const decimal MaxAmount = 9_999_999_999_999_999.99m;
    public const int MaxUdhaariNumberLength = 40;
    public const int MaxNotesLength = 500;
    public const int MaxReferenceLength = 100;
    public const int MaxPaymentModeLength = 30;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid CustomerId { get; private set; }
    public string UdhaariNumber { get; private set; } = default!;
    public string UdhaariType { get; private set; } = default!;
    public decimal Amount { get; private set; }
    public DateOnly EntryDate { get; private set; }
    public DateOnly? DueDate { get; private set; }
    public string Notes { get; private set; } = default!;
    public string? Reference { get; private set; }
    public string? PaymentMode { get; private set; }
    public Guid? PaymentAccountId { get; private set; }
    public Guid? ApprovalRequestId { get; private set; }
    public bool CreditLimitApprovalOverride { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public string? IdempotencyKey { get; private set; }

    private CustomerUdhaari() { }

    public static string GenerateUdhaariNumber(DateOnly entryDate, Guid id)
        => $"UDH-{entryDate:yyyyMMdd}-{id.ToString("N")[..8].ToUpperInvariant()}";

    public static CustomerUdhaari Create(
        Guid tenantId,
        Guid branchId,
        Guid customerId,
        string udhaariType,
        decimal amount,
        DateOnly entryDate,
        DateOnly? dueDate,
        string notes,
        string? reference,
        string? paymentMode,
        Guid? paymentAccountId,
        Guid createdBy,
        DateTimeOffset createdAt,
        Guid? approvalRequestId = null,
        bool creditLimitApprovalOverride = false,
        string? deviceId = null,
        string? operationId = null,
        string? idempotencyKey = null,
        Guid? id = null,
        string? udhaariNumber = null)
    {
        var resolvedId = id ?? Guid.NewGuid();
        var resolvedNumber = string.IsNullOrWhiteSpace(udhaariNumber)
            ? GenerateUdhaariNumber(entryDate, resolvedId)
            : udhaariNumber.Trim();

        return Build(
            resolvedId, tenantId, branchId, customerId, resolvedNumber, udhaariType, amount,
            entryDate, dueDate, notes, reference, paymentMode, paymentAccountId,
            approvalRequestId, creditLimitApprovalOverride, createdBy, createdAt,
            deviceId, operationId, idempotencyKey);
    }

    public static CustomerUdhaari Rehydrate(
        Guid id,
        Guid tenantId,
        Guid branchId,
        Guid customerId,
        string udhaariNumber,
        string udhaariType,
        decimal amount,
        DateOnly entryDate,
        DateOnly? dueDate,
        string notes,
        string? reference,
        string? paymentMode,
        Guid? paymentAccountId,
        Guid? approvalRequestId,
        bool creditLimitApprovalOverride,
        Guid createdBy,
        DateTimeOffset createdAt,
        string? deviceId = null,
        string? operationId = null,
        string? idempotencyKey = null)
    {
        return Build(
            id, tenantId, branchId, customerId, udhaariNumber, udhaariType, amount,
            entryDate, dueDate, notes, reference, paymentMode, paymentAccountId,
            approvalRequestId, creditLimitApprovalOverride, createdBy, createdAt,
            deviceId, operationId, idempotencyKey);
    }

    private static CustomerUdhaari Build(
        Guid id,
        Guid tenantId,
        Guid branchId,
        Guid customerId,
        string udhaariNumber,
        string udhaariType,
        decimal amount,
        DateOnly entryDate,
        DateOnly? dueDate,
        string notes,
        string? reference,
        string? paymentMode,
        Guid? paymentAccountId,
        Guid? approvalRequestId,
        bool creditLimitApprovalOverride,
        Guid createdBy,
        DateTimeOffset createdAt,
        string? deviceId,
        string? operationId,
        string? idempotencyKey)
    {
        if (id == Guid.Empty)
            throw new DomainValidationException("invalid_udhaari_id", "Udhaari ID is required.");
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Branch ID is required.");
        if (customerId == Guid.Empty)
            throw new DomainValidationException("invalid_customer_id", "Customer ID is required.");
        if (createdBy == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "CreatedBy user ID is required.");
        if (entryDate == default)
            throw new DomainValidationException("invalid_udhaari_date", "Entry date is required.");
        if (dueDate.HasValue && dueDate.Value < entryDate)
            throw new DomainValidationException("invalid_udhaari_due_date", "Due date cannot be earlier than the entry date.");
        if (string.IsNullOrWhiteSpace(udhaariNumber)
            || udhaariNumber.Trim().Length > MaxUdhaariNumberLength
            || Customer.ContainsInvalidCharacters(udhaariNumber.Trim()))
            throw new DomainValidationException("invalid_udhaari_number", $"Udhaari number must be between 1 and {MaxUdhaariNumberLength} valid characters.");
        if (approvalRequestId == Guid.Empty)
            throw new DomainValidationException("invalid_approval_record", "Approval request ID cannot be empty.");

        ValidateAmount(amount);
        var normalizedType = CustomerUdhaariType.Normalize(udhaariType);
        var normalizedNotes = NormalizeRequiredText(notes, MaxNotesLength, "udhaari_notes_required", "invalid_udhaari_notes", "Notes / reason");
        var normalizedRef = NormalizeOptionalText(reference, MaxReferenceLength, "invalid_udhaari_reference", "Reference");

        string? normalizedMode = null;
        Guid? normalizedAccountId = null;

        if (normalizedType == CustomerUdhaariType.CashGiven)
        {
            if (string.IsNullOrWhiteSpace(paymentMode))
                throw new DomainValidationException("udhaari_payment_mode_required", "Payment mode is required when udhaari type is CashGiven.");
            normalizedMode = paymentMode.Trim();
            if (normalizedMode.Length > MaxPaymentModeLength || Customer.ContainsInvalidCharacters(normalizedMode))
                throw new DomainValidationException("invalid_payment_mode", $"Payment mode must be {MaxPaymentModeLength} characters or fewer.");
            if (!paymentAccountId.HasValue || paymentAccountId.Value == Guid.Empty)
                throw new DomainValidationException("udhaari_payment_account_required", "A valid payment account is required when udhaari type is CashGiven.");
            normalizedAccountId = paymentAccountId.Value;
        }
        else
        {
            if (paymentAccountId.HasValue)
                throw new DomainValidationException("udhaari_payment_account_forbidden", "UnitemizedCredit udhaari must not specify a payment account.");
            if (!string.IsNullOrWhiteSpace(paymentMode))
                throw new DomainValidationException("udhaari_payment_mode_forbidden", "UnitemizedCredit udhaari must not specify a payment mode.");
        }

        return new CustomerUdhaari
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            CustomerId = customerId,
            UdhaariNumber = udhaariNumber.Trim(),
            UdhaariType = normalizedType,
            Amount = amount,
            EntryDate = entryDate,
            DueDate = dueDate,
            Notes = normalizedNotes,
            Reference = normalizedRef,
            PaymentMode = normalizedMode,
            PaymentAccountId = normalizedAccountId,
            ApprovalRequestId = approvalRequestId,
            CreditLimitApprovalOverride = creditLimitApprovalOverride,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            IdempotencyKey = AttributionNormalizer.Normalize(idempotencyKey)
        };
    }

    public static void ValidateAmount(decimal amount)
    {
        if (amount <= 0m)
            throw new DomainValidationException("invalid_udhaari_amount", "Udhaari amount must be greater than zero.");
        if (amount > MaxAmount)
            throw new DomainValidationException("invalid_udhaari_amount", $"Udhaari amount must not exceed {MaxAmount:F2}.");
        if (decimal.Round(amount, 2) != amount)
            throw new DomainValidationException("invalid_udhaari_amount", "Udhaari amount cannot have more than 2 decimal places.");
    }

    public static string NormalizeRequiredText(
        string? value,
        int maxLength,
        string requiredCode,
        string invalidCode,
        string label)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new DomainValidationException(requiredCode, $"{label} is required.");
        if (Customer.ContainsInvalidCharacters(value))
            throw new DomainValidationException(invalidCode, $"{label} contains invalid characters.");
        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
            throw new DomainValidationException(invalidCode, $"{label} must be {maxLength} characters or fewer.");
        return trimmed;
    }

    public static string? NormalizeOptionalText(string? value, int maxLength, string invalidCode, string label)
    {
        if (value is null) return null;
        if (Customer.ContainsInvalidCharacters(value))
            throw new DomainValidationException(invalidCode, $"{label} contains invalid characters.");
        var trimmed = value.Trim();
        if (trimmed.Length == 0) return null;
        if (trimmed.Length > maxLength)
            throw new DomainValidationException(invalidCode, $"{label} must be {maxLength} characters or fewer.");
        return trimmed;
    }
}

/// <summary>
/// Immutable append-only reversal linked to a <see cref="CustomerUdhaari"/> entry.
/// Never updates or deletes the original udhaari or ledger rows.
/// </summary>
public class CustomerUdhaariReversal
{
    public const int MaxReasonLength = 500;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid CustomerUdhaariId { get; private set; }
    public decimal Amount { get; private set; }
    public DateOnly ReversalDate { get; private set; }
    public string Reason { get; private set; } = default!;
    public Guid? PaymentAccountId { get; private set; }
    public Guid ReversedBy { get; private set; }
    public DateTimeOffset ReversedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public string? IdempotencyKey { get; private set; }

    private CustomerUdhaariReversal() { }

    public static CustomerUdhaariReversal Create(
        CustomerUdhaari original,
        DateOnly reversalDate,
        string reason,
        Guid reversedBy,
        DateTimeOffset reversedAt,
        string? deviceId = null,
        string? operationId = null,
        string? idempotencyKey = null,
        Guid? id = null)
    {
        ArgumentNullException.ThrowIfNull(original);
        return Build(
            id ?? Guid.NewGuid(),
            original.TenantId,
            original.BranchId,
            original.CustomerId,
            original.Id,
            original.Amount,
            reversalDate,
            reason,
            original.UdhaariType == CustomerUdhaariType.CashGiven ? original.PaymentAccountId : null,
            reversedBy,
            reversedAt,
            deviceId,
            operationId,
            idempotencyKey);
    }

    public static CustomerUdhaariReversal Rehydrate(
        Guid id,
        Guid tenantId,
        Guid branchId,
        Guid customerId,
        Guid customerUdhaariId,
        decimal amount,
        DateOnly reversalDate,
        string reason,
        Guid? paymentAccountId,
        Guid reversedBy,
        DateTimeOffset reversedAt,
        string? deviceId = null,
        string? operationId = null,
        string? idempotencyKey = null)
    {
        return Build(
            id, tenantId, branchId, customerId, customerUdhaariId, amount,
            reversalDate, reason, paymentAccountId, reversedBy, reversedAt,
            deviceId, operationId, idempotencyKey);
    }

    private static CustomerUdhaariReversal Build(
        Guid id,
        Guid tenantId,
        Guid branchId,
        Guid customerId,
        Guid customerUdhaariId,
        decimal amount,
        DateOnly reversalDate,
        string reason,
        Guid? paymentAccountId,
        Guid reversedBy,
        DateTimeOffset reversedAt,
        string? deviceId,
        string? operationId,
        string? idempotencyKey)
    {
        if (id == Guid.Empty)
            throw new DomainValidationException("invalid_udhaari_reversal_id", "Reversal ID is required.");
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_tenant_id", "Tenant ID is required.");
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Branch ID is required.");
        if (customerId == Guid.Empty)
            throw new DomainValidationException("invalid_customer_id", "Customer ID is required.");
        if (customerUdhaariId == Guid.Empty)
            throw new DomainValidationException("udhaari_not_found", "Original udhaari ID is required.");
        if (reversedBy == Guid.Empty)
            throw new DomainValidationException("invalid_user_id", "ReversedBy user ID is required.");
        if (reversalDate == default)
            throw new DomainValidationException("invalid_udhaari_date", "Reversal date is required.");
        if (paymentAccountId == Guid.Empty)
            throw new DomainValidationException("invalid_payment_account_id", "Payment account ID cannot be empty.");

        CustomerUdhaari.ValidateAmount(amount);
        var normalizedReason = CustomerUdhaari.NormalizeRequiredText(
            reason, MaxReasonLength, "udhaari_reversal_reason_required", "invalid_udhaari_reversal_reason", "Reversal reason");

        return new CustomerUdhaariReversal
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            CustomerId = customerId,
            CustomerUdhaariId = customerUdhaariId,
            Amount = amount,
            ReversalDate = reversalDate,
            Reason = normalizedReason,
            PaymentAccountId = paymentAccountId,
            ReversedBy = reversedBy,
            ReversedAt = reversedAt,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            IdempotencyKey = AttributionNormalizer.Normalize(idempotencyKey)
        };
    }
}
