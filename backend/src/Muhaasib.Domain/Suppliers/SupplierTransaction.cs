using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Suppliers;

public class SupplierTransaction
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid SupplierId { get; private set; }
    public Guid? BranchId { get; private set; }
    public string Type { get; private set; } = default!;
    public decimal Amount { get; private set; }
    public string? PaymentMode { get; private set; }
    public Guid? PaymentAccountId { get; private set; }
    public string? ReferenceNo { get; private set; }
    public DateOnly TxnDate { get; private set; }
    public string? Notes { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public Guid? ApprovalRequestId { get; private set; }

    private SupplierTransaction() { }

    public static SupplierTransaction Create(
        Guid tenantId,
        Guid supplierId,
        Guid? branchId,
        string type,
        decimal amount,
        string? paymentMode,
        string? referenceNo,
        DateOnly txnDate,
        string? notes,
        Guid createdBy,
        DateTimeOffset? createdAt = null,
        string? deviceId = null,
        string? operationId = null,
        Guid? paymentAccountId = null,
        Guid? approvalRequestId = null)
    {
        if (amount <= 0)
            throw new DomainValidationException("invalid_amount", "Transaction amount must be positive.");

        if (!SupplierTransactionType.IsValid(type))
            throw new DomainValidationException("invalid_transaction_type", $"Unknown transaction type '{type}'.");

        if (paymentAccountId == Guid.Empty)
            throw new DomainValidationException("invalid_payment_account_id", "Payment account ID cannot be empty.");

        if (approvalRequestId == Guid.Empty)
            throw new DomainValidationException("invalid_approval_record", "Approval request ID cannot be empty.");

        string? normalizedPaymentMode = null;
        if (type == SupplierTransactionType.Payment)
        {
            if (string.IsNullOrWhiteSpace(paymentMode) || !SupplierPaymentMode.IsValid(paymentMode))
                throw new DomainValidationException("invalid_payment_mode", "Payment mode is required and must be valid for Payment transactions.");
            normalizedPaymentMode = SupplierPaymentMode.Normalize(paymentMode);
            if (string.Equals(normalizedPaymentMode, SupplierPaymentMode.Credit, StringComparison.Ordinal))
                throw new DomainValidationException("invalid_payment_mode", "Credit mode cannot be used for supplier Payment transactions.");
        }
        else if (paymentMode != null)
        {
            if (!SupplierPaymentMode.IsValid(paymentMode))
                throw new DomainValidationException("invalid_payment_mode", $"Unknown payment mode '{paymentMode}'.");
            normalizedPaymentMode = SupplierPaymentMode.Normalize(paymentMode);
        }

        return new SupplierTransaction
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            SupplierId = supplierId,
            BranchId = branchId,
            Type = type,
            Amount = amount,
            PaymentMode = normalizedPaymentMode,
            PaymentAccountId = paymentAccountId,
            ReferenceNo = referenceNo,
            TxnDate = txnDate,
            Notes = notes,
            CreatedBy = createdBy,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow(),
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId),
            ApprovalRequestId = approvalRequestId
        };
    }

    public static SupplierTransaction Rehydrate(
        Guid id, Guid tenantId, Guid supplierId, Guid? branchId, string type,
        decimal amount, string? paymentMode, string? referenceNo, DateOnly txnDate,
        string? notes, Guid createdBy, DateTimeOffset createdAt,
        string? deviceId = null, string? operationId = null,
        Guid? paymentAccountId = null, Guid? approvalRequestId = null)
    {
        if (paymentAccountId == Guid.Empty)
            throw new DomainValidationException("invalid_payment_account_id", "Payment account ID cannot be empty.");

        if (approvalRequestId == Guid.Empty)
            throw new DomainValidationException("invalid_approval_record", "Approval request ID cannot be empty.");

        var normalizedPaymentMode = paymentMode is null ? null : SupplierPaymentMode.Normalize(paymentMode);

        return new SupplierTransaction
        {
            Id = id,
            TenantId = tenantId,
            SupplierId = supplierId,
            BranchId = branchId,
            Type = type,
            Amount = amount,
            PaymentMode = normalizedPaymentMode,
            PaymentAccountId = paymentAccountId,
            ReferenceNo = referenceNo,
            TxnDate = txnDate,
            Notes = notes,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId),
            ApprovalRequestId = approvalRequestId
        };
    }
}
