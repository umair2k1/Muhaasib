using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Customers;

/// <summary>
/// Immutable auditable allocation linking a portion of a <see cref="CustomerAccountPayment"/>
/// to either a specific customer invoice (<see cref="Sales.Sale"/>) or a standalone udhaari entry
/// (<see cref="CustomerUdhaari"/>) — never both and never neither.
/// Cross-shop allocations record both <see cref="SourceBranchId"/> and <see cref="TargetBranchId"/>
/// so per-shop ledgers remain reconciled via paired transfer entries.
/// </summary>
public class CustomerPaymentAllocation
{
    public const int MaxNotesLength = 500;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid CustomerAccountPaymentId { get; private set; }
    public Guid? SaleId { get; private set; }
    public Guid? CustomerUdhaariId { get; private set; }
    public Guid SourceBranchId { get; private set; }
    public Guid TargetBranchId { get; private set; }
    public Guid AllocationBatchId { get; private set; }
    public decimal Amount { get; private set; }
    public string AllocationType { get; private set; } = default!;
    public DateOnly AllocationDate { get; private set; }
    public Guid AllocatedBy { get; private set; }
    public string? Notes { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public string? IdempotencyKey { get; private set; }

    private CustomerPaymentAllocation() { }

    public static CustomerPaymentAllocation Create(
        Guid tenantId,
        Guid customerId,
        Guid customerAccountPaymentId,
        Guid? saleId,
        Guid sourceBranchId,
        Guid targetBranchId,
        Guid allocationBatchId,
        decimal amount,
        string allocationType,
        DateOnly allocationDate,
        Guid allocatedBy,
        string? notes = null,
        DateTimeOffset? createdAt = null,
        string? deviceId = null,
        string? operationId = null,
        string? idempotencyKey = null,
        Guid? customerUdhaariId = null)
    {
        ValidateCore(customerId, customerAccountPaymentId, saleId, customerUdhaariId, sourceBranchId, targetBranchId, allocationBatchId, amount);
        var normalizedType = ValidateAllocationType(allocationType);
        var normalizedNotes = CustomerAccountPayment.NormalizeText(notes, MaxNotesLength, "invalid_allocation_notes", "Allocation notes");

        return new CustomerPaymentAllocation
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            CustomerId = customerId,
            CustomerAccountPaymentId = customerAccountPaymentId,
            SaleId = saleId,
            CustomerUdhaariId = customerUdhaariId,
            SourceBranchId = sourceBranchId,
            TargetBranchId = targetBranchId,
            AllocationBatchId = allocationBatchId,
            Amount = amount,
            AllocationType = normalizedType,
            AllocationDate = allocationDate,
            AllocatedBy = allocatedBy,
            Notes = normalizedNotes,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow(),
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            IdempotencyKey = AttributionNormalizer.Normalize(idempotencyKey)
        };
    }

    public static CustomerPaymentAllocation Rehydrate(
        Guid id,
        Guid tenantId,
        Guid customerId,
        Guid customerAccountPaymentId,
        Guid? saleId,
        Guid sourceBranchId,
        Guid targetBranchId,
        Guid allocationBatchId,
        decimal amount,
        string allocationType,
        DateOnly allocationDate,
        Guid allocatedBy,
        string? notes,
        DateTimeOffset createdAt,
        string? deviceId = null,
        string? operationId = null,
        string? idempotencyKey = null,
        Guid? customerUdhaariId = null)
    {
        ValidateCore(customerId, customerAccountPaymentId, saleId, customerUdhaariId, sourceBranchId, targetBranchId, allocationBatchId, amount);
        var normalizedType = ValidateAllocationType(allocationType);
        var normalizedNotes = CustomerAccountPayment.NormalizeText(notes, MaxNotesLength, "invalid_allocation_notes", "Allocation notes");

        return new CustomerPaymentAllocation
        {
            Id = id,
            TenantId = tenantId,
            CustomerId = customerId,
            CustomerAccountPaymentId = customerAccountPaymentId,
            SaleId = saleId,
            CustomerUdhaariId = customerUdhaariId,
            SourceBranchId = sourceBranchId,
            TargetBranchId = targetBranchId,
            AllocationBatchId = allocationBatchId,
            Amount = amount,
            AllocationType = normalizedType,
            AllocationDate = allocationDate,
            AllocatedBy = allocatedBy,
            Notes = normalizedNotes,
            CreatedAt = createdAt,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId),
            IdempotencyKey = AttributionNormalizer.Normalize(idempotencyKey)
        };
    }

    private static void ValidateCore(
        Guid customerId,
        Guid customerAccountPaymentId,
        Guid? saleId,
        Guid? customerUdhaariId,
        Guid sourceBranchId,
        Guid targetBranchId,
        Guid allocationBatchId,
        decimal amount)
    {
        if (customerId == Guid.Empty)
            throw new DomainValidationException("invalid_customer_id", "Customer ID is required.");
        if (customerAccountPaymentId == Guid.Empty)
            throw new DomainValidationException("payment_not_found", "Account payment ID is required.");
        if (saleId == Guid.Empty)
            throw new DomainValidationException("sale_not_found", "Sale ID cannot be empty.");
        if (customerUdhaariId == Guid.Empty)
            throw new DomainValidationException("udhaari_not_found", "Udhaari ID cannot be empty.");
        if (saleId.HasValue == customerUdhaariId.HasValue)
            throw new DomainValidationException("invalid_allocation_target", "Each allocation must target either a Sale or a CustomerUdhaari, not both or neither.");
        if (sourceBranchId == Guid.Empty || targetBranchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Source and target branch IDs are required.");
        if (allocationBatchId == Guid.Empty)
            throw new DomainValidationException("invalid_allocation_batch", "Allocation batch ID is required.");
        if (amount <= 0)
            throw new DomainValidationException("invalid_allocation_amount", "Allocation amount must be positive.");
        if (amount > CustomerAccountPayment.MaxAmount)
            throw new DomainValidationException("invalid_allocation_amount", $"Allocation amount must not exceed {CustomerAccountPayment.MaxAmount:F2}.");
    }

    public static string ValidateAllocationType(string? allocationType)
    {
        var trimmed = allocationType?.Trim() ?? string.Empty;
        if (!CustomerPaymentAllocationType.All.Contains(trimmed))
            throw new DomainValidationException("invalid_allocation_type", $"Unknown allocation type '{allocationType}'.");
        return CustomerPaymentAllocationType.Normalize(trimmed);
    }
}
