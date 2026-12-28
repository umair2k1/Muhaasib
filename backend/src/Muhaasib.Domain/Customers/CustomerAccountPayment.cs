using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Domain.Customers;

/// <summary>
/// Immutable account-level customer payment received at a specific shop/branch.
/// Immediately reduces the customer's consolidated and receiving-shop ledger balance
/// while remaining unallocated until allocated to one or more invoices via
/// <see cref="CustomerPaymentAllocation"/> rows.
/// </summary>
public class CustomerAccountPayment
{
    public const int MaxReferenceLength = 120;
    public const int MaxNotesLength = 500;
    public const decimal MaxAmount = 9_999_999_999_999_999.99m;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid BranchId { get; private set; }
    public decimal Amount { get; private set; }
    public string PaymentMode { get; private set; } = default!;
    public Guid? PaymentAccountId { get; private set; }
    public DateOnly PaymentDate { get; private set; }
    public string? Reference { get; private set; }
    public string? Notes { get; private set; }
    public Guid ReceivedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public string? IdempotencyKey { get; private set; }

    private CustomerAccountPayment() { }

    public static CustomerAccountPayment Create(
        Guid tenantId,
        Guid customerId,
        Guid branchId,
        decimal amount,
        string paymentMode,
        DateOnly paymentDate,
        Guid receivedBy,
        string? reference = null,
        string? notes = null,
        DateTimeOffset? createdAt = null,
        string? deviceId = null,
        string? operationId = null,
        string? idempotencyKey = null,
        Guid? paymentAccountId = null)
    {
        if (customerId == Guid.Empty)
            throw new DomainValidationException("invalid_customer_id", "Customer ID is required.");
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Receiving branch ID is required.");
        if (amount <= 0)
            throw new DomainValidationException("invalid_payment_amount", "Payment amount must be positive.");
        if (amount > MaxAmount)
            throw new DomainValidationException("invalid_payment_amount", $"Payment amount must not exceed {MaxAmount:F2}.");
        if (paymentAccountId == Guid.Empty)
            throw new DomainValidationException("invalid_payment_account_id", "Payment account ID cannot be empty.");

        var normalizedMode = ValidatePaymentMode(paymentMode);
        var normalizedReference = NormalizeText(reference, MaxReferenceLength, "invalid_payment_reference", "Payment reference");
        var normalizedNotes = NormalizeText(notes, MaxNotesLength, "invalid_payment_notes", "Payment notes");

        return new CustomerAccountPayment
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            CustomerId = customerId,
            BranchId = branchId,
            Amount = amount,
            PaymentMode = normalizedMode,
            PaymentAccountId = paymentAccountId,
            PaymentDate = paymentDate,
            Reference = normalizedReference,
            Notes = normalizedNotes,
            ReceivedBy = receivedBy,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow(),
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            IdempotencyKey = AttributionNormalizer.Normalize(idempotencyKey)
        };
    }

    public static CustomerAccountPayment Rehydrate(
        Guid id,
        Guid tenantId,
        Guid customerId,
        Guid branchId,
        decimal amount,
        string paymentMode,
        DateOnly paymentDate,
        string? reference,
        string? notes,
        Guid receivedBy,
        DateTimeOffset createdAt,
        string? deviceId = null,
        string? operationId = null,
        string? idempotencyKey = null,
        Guid? paymentAccountId = null)
    {
        if (customerId == Guid.Empty)
            throw new DomainValidationException("invalid_customer_id", "Customer ID is required.");
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Receiving branch ID is required.");
        if (amount <= 0)
            throw new DomainValidationException("invalid_payment_amount", "Payment amount must be positive.");
        if (amount > MaxAmount)
            throw new DomainValidationException("invalid_payment_amount", $"Payment amount must not exceed {MaxAmount:F2}.");
        if (paymentAccountId == Guid.Empty)
            throw new DomainValidationException("invalid_payment_account_id", "Payment account ID cannot be empty.");

        var normalizedMode = ValidatePaymentMode(paymentMode);
        var normalizedReference = NormalizeText(reference, MaxReferenceLength, "invalid_payment_reference", "Payment reference");
        var normalizedNotes = NormalizeText(notes, MaxNotesLength, "invalid_payment_notes", "Payment notes");

        return new CustomerAccountPayment
        {
            Id = id,
            TenantId = tenantId,
            CustomerId = customerId,
            BranchId = branchId,
            Amount = amount,
            PaymentMode = normalizedMode,
            PaymentAccountId = paymentAccountId,
            PaymentDate = paymentDate,
            Reference = normalizedReference,
            Notes = normalizedNotes,
            ReceivedBy = receivedBy,
            CreatedAt = createdAt,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            IdempotencyKey = AttributionNormalizer.Normalize(idempotencyKey)
        };
    }

    public static string ValidatePaymentMode(string? paymentMode)
    {
        var trimmed = paymentMode?.Trim() ?? string.Empty;
        if (!Sales.PaymentMode.All.Contains(trimmed))
            throw new DomainValidationException("invalid_payment_mode", $"Unknown payment mode '{paymentMode}'.");

        var normalized = Sales.PaymentMode.Normalize(trimmed);
        if (string.Equals(normalized, Sales.PaymentMode.Credit, StringComparison.OrdinalIgnoreCase))
            throw new DomainValidationException("invalid_payment_mode", "Credit mode cannot be used to record a customer payment.");
        if (string.Equals(normalized, Sales.PaymentMode.SavingsRedemption, StringComparison.OrdinalIgnoreCase))
            throw new DomainValidationException("invalid_payment_mode", "SavingsRedemption mode cannot be used to record a customer account payment.");

        return normalized;
    }

    public static string? NormalizeText(string? value, int maxLength, string errorCode, string label)
    {
        if (value is null) return null;
        if (Customer.ContainsInvalidCharacters(value))
            throw new DomainValidationException(errorCode, $"{label} contains invalid characters.");

        var trimmed = value.Trim();
        if (trimmed.Length == 0) return null;
        if (trimmed.Length > maxLength)
            throw new DomainValidationException(errorCode, $"{label} must be {maxLength} characters or fewer.");

        return trimmed;
    }
}
