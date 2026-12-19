using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Customers.AccountPayments.AllocateCustomerPayment;

public record AllocateCustomerPaymentCommand(
    Guid CustomerId,
    Guid PaymentId,
    IReadOnlyList<PaymentAllocationLineInput> Allocations,
    string? Notes = null) : IRequest<AllocateCustomerPaymentResult>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "pos:checkout";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"customers.payment.allocate:{PaymentId}";
    public bool IdempotencyRequired => true;
}

public record AllocateCustomerPaymentResult(
    Guid? AllocationBatchId,
    Guid PaymentId,
    decimal AllocatedAmount,
    decimal RemainingUnallocated,
    decimal ConsolidatedBalance,
    IReadOnlyList<CustomerPaymentAllocationDto> Allocations);
