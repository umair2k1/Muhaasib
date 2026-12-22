using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.FinanceOps;

public class LiabilityPayment
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid LiabilityId { get; private set; }
    public decimal Amount { get; private set; }
    public string PaymentMode { get; private set; } = default!;
    public Guid? PaymentAccountId { get; private set; }
    public DateOnly PaymentDate { get; private set; }
    public string? Notes { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }

    private LiabilityPayment() { }

    public static LiabilityPayment Create(
        Guid tenantId,
        Guid liabilityId,
        decimal amount,
        string paymentMode,
        DateOnly paymentDate,
        string? notes,
        DateTimeOffset? createdAt = null,
        string? deviceId = null,
        string? operationId = null,
        Guid? paymentAccountId = null)
    {
        if (amount <= 0)
            throw new DomainValidationException("invalid_payment_amount", "Payment amount must be positive.");

        if (string.IsNullOrWhiteSpace(paymentMode))
            throw new DomainValidationException("payment_mode_required", "Payment mode is required.");

        if (paymentAccountId == Guid.Empty)
            throw new DomainValidationException("invalid_payment_account_id", "Payment account ID cannot be empty.");

        return new LiabilityPayment
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            LiabilityId = liabilityId,
            Amount = amount,
            PaymentMode = paymentMode.Trim(),
            PaymentAccountId = paymentAccountId,
            PaymentDate = paymentDate,
            Notes = notes,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow(),
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId)
        };
    }

    public static LiabilityPayment Rehydrate(
        Guid id, Guid tenantId, Guid liabilityId, decimal amount,
        string paymentMode, DateOnly paymentDate, string? notes, DateTimeOffset createdAt,
        string? deviceId = null, string? operationId = null,
        Guid? paymentAccountId = null)
    {
        if (paymentAccountId == Guid.Empty)
            throw new DomainValidationException("invalid_payment_account_id", "Payment account ID cannot be empty.");

        return new LiabilityPayment
        {
            Id = id,
            TenantId = tenantId,
            LiabilityId = liabilityId,
            Amount = amount,
            PaymentMode = paymentMode,
            PaymentAccountId = paymentAccountId,
            PaymentDate = paymentDate,
            Notes = notes,
            CreatedAt = createdAt,
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId)
        };
    }
}
