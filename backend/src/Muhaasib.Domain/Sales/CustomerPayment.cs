using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Sales;

public class CustomerPayment
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid SaleId { get; private set; }
    public decimal Amount { get; private set; }
    public string PaymentMode { get; private set; } = default!;
    public Guid? PaymentAccountId { get; private set; }
    public DateOnly PaymentDate { get; private set; }
    public Guid ReceivedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public string? IdempotencyKey { get; private set; }

    private CustomerPayment() { }

    public static CustomerPayment Create(Guid tenantId, Guid saleId, decimal amount,
        string paymentMode, DateOnly paymentDate, Guid receivedBy, DateTimeOffset? createdAt = null,
        string? deviceId = null, string? operationId = null, string? idempotencyKey = null,
        Guid? paymentAccountId = null)
    {
        if (amount <= 0) throw new DomainValidationException("invalid_payment_amount", "Payment amount must be positive.");
        if (paymentAccountId == Guid.Empty) throw new DomainValidationException("invalid_payment_account_id", "Payment account ID cannot be empty.");
        var trimmed = paymentMode?.Trim() ?? string.Empty;
        if (!Sales.PaymentMode.All.Contains(trimmed))
            throw new DomainValidationException("invalid_payment_mode", $"Unknown payment mode '{paymentMode}'.");
        return new CustomerPayment
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            SaleId = saleId,
            Amount = amount,
            PaymentMode = Sales.PaymentMode.Normalize(trimmed),
            PaymentAccountId = paymentAccountId,
            PaymentDate = paymentDate,
            ReceivedBy = receivedBy,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow(),
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId),
            IdempotencyKey = Common.AttributionNormalizer.Normalize(idempotencyKey)
        };
    }

    public static CustomerPayment Rehydrate(
        Guid id, Guid tenantId, Guid saleId, decimal amount,
        string paymentMode, DateOnly paymentDate, Guid receivedBy, DateTimeOffset createdAt,
        string? deviceId = null, string? operationId = null, string? idempotencyKey = null,
        Guid? paymentAccountId = null)
    {
        if (paymentAccountId == Guid.Empty) throw new DomainValidationException("invalid_payment_account_id", "Payment account ID cannot be empty.");
        return new CustomerPayment
        {
            Id = id,
            TenantId = tenantId,
            SaleId = saleId,
            Amount = amount,
            PaymentMode = paymentMode,
            PaymentAccountId = paymentAccountId,
            PaymentDate = paymentDate,
            ReceivedBy = receivedBy,
            CreatedAt = createdAt,
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId),
            IdempotencyKey = Common.AttributionNormalizer.Normalize(idempotencyKey)
        };
    }
}
