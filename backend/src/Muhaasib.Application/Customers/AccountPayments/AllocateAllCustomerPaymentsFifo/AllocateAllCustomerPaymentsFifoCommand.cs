using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Customers.AccountPayments.AllocateAllCustomerPaymentsFifo;

public record AllocateAllCustomerPaymentsFifoCommand(
    Guid CustomerId,
    Guid? SourceBranchId = null,
    Guid? TargetBranchId = null,
    string? Notes = null) : IRequest<AllocateAllCustomerPaymentsFifoResult>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "pos:checkout";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"customers.payment.allocate_all_fifo:{CustomerId}";
    public bool IdempotencyRequired => true;
}

public record AllocateAllCustomerPaymentsFifoResult(
    Guid? AllocationBatchId,
    decimal TotalAllocatedAmount,
    decimal RemainingTotalUnallocated,
    decimal ConsolidatedBalance,
    IReadOnlyList<CustomerPaymentAllocationDto> Allocations);
