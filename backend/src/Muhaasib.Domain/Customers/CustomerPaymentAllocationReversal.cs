using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Customers;

/// <summary>
/// Immutable append-only reversal releasing a <see cref="CustomerPaymentAllocation"/>
/// back to its source <see cref="CustomerAccountPayment"/>'s unallocated balance
/// (e.g., when the allocated invoice is voided). Never mutates or deletes the original
/// payment or allocation rows.
/// </summary>
public class CustomerPaymentAllocationReversal
{
    public const int MaxReasonLength = 500;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid CustomerPaymentAllocationId { get; private set; }
    public Guid CustomerAccountPaymentId { get; private set; }
    public Guid? SaleId { get; private set; }
    public Guid? CustomerUdhaariId { get; private set; }
    public Guid SourceBranchId { get; private set; }
    public Guid TargetBranchId { get; private set; }
    public decimal Amount { get; private set; }
    public DateOnly ReversalDate { get; private set; }
    public string Reason { get; private set; } = default!;
    public Guid? ReversedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private CustomerPaymentAllocationReversal() { }

    public static CustomerPaymentAllocationReversal Create(
        CustomerPaymentAllocation allocation,
        DateOnly reversalDate,
        string reason,
        Guid? reversedBy,
        DateTimeOffset? createdAt = null)
    {
        ArgumentNullException.ThrowIfNull(allocation);
        var normalizedReason = CustomerAccountPayment.NormalizeText(
            reason, MaxReasonLength, "invalid_allocation_notes", "Reversal reason")
            ?? "Invoice voided";

        return new CustomerPaymentAllocationReversal
        {
            Id = Guid.NewGuid(),
            TenantId = allocation.TenantId,
            CustomerId = allocation.CustomerId,
            CustomerPaymentAllocationId = allocation.Id,
            CustomerAccountPaymentId = allocation.CustomerAccountPaymentId,
            SaleId = allocation.SaleId,
            CustomerUdhaariId = allocation.CustomerUdhaariId,
            SourceBranchId = allocation.SourceBranchId,
            TargetBranchId = allocation.TargetBranchId,
            Amount = allocation.Amount,
            ReversalDate = reversalDate,
            Reason = normalizedReason,
            ReversedBy = reversedBy,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow()
        };
    }

    public static CustomerPaymentAllocationReversal Rehydrate(
        Guid id,
        Guid tenantId,
        Guid customerId,
        Guid customerPaymentAllocationId,
        Guid customerAccountPaymentId,
        Guid? saleId,
        Guid sourceBranchId,
        Guid targetBranchId,
        decimal amount,
        DateOnly reversalDate,
        string reason,
        Guid? reversedBy,
        DateTimeOffset createdAt,
        Guid? customerUdhaariId = null)
    {
        if (customerId == Guid.Empty)
            throw new DomainValidationException("invalid_customer_id", "Customer ID is required.");
        if (customerPaymentAllocationId == Guid.Empty)
            throw new DomainValidationException("invalid_allocation_batch", "Allocation ID is required.");
        if (customerAccountPaymentId == Guid.Empty)
            throw new DomainValidationException("payment_not_found", "Account payment ID is required.");
        if (saleId == Guid.Empty)
            throw new DomainValidationException("sale_not_found", "Sale ID cannot be empty.");
        if (customerUdhaariId == Guid.Empty)
            throw new DomainValidationException("udhaari_not_found", "Udhaari ID cannot be empty.");
        if (saleId.HasValue == customerUdhaariId.HasValue)
            throw new DomainValidationException("invalid_allocation_target", "Each allocation reversal must target either a Sale or a CustomerUdhaari, not both or neither.");
        if (sourceBranchId == Guid.Empty || targetBranchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Source and target branch IDs are required.");
        if (amount <= 0 || amount > CustomerAccountPayment.MaxAmount)
            throw new DomainValidationException("invalid_allocation_amount", "Reversal amount must be positive and within numeric(18,2) range.");

        var normalizedReason = CustomerAccountPayment.NormalizeText(
            reason, MaxReasonLength, "invalid_allocation_notes", "Reversal reason")
            ?? "Invoice voided";

        return new CustomerPaymentAllocationReversal
        {
            Id = id,
            TenantId = tenantId,
            CustomerId = customerId,
            CustomerPaymentAllocationId = customerPaymentAllocationId,
            CustomerAccountPaymentId = customerAccountPaymentId,
            SaleId = saleId,
            CustomerUdhaariId = customerUdhaariId,
            SourceBranchId = sourceBranchId,
            TargetBranchId = targetBranchId,
            Amount = amount,
            ReversalDate = reversalDate,
            Reason = normalizedReason,
            ReversedBy = reversedBy,
            CreatedAt = createdAt
        };
    }
}
