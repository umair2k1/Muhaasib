using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Customers.AccountPayments.RecordCustomerAccountPayment;

public record RecordCustomerAccountPaymentCommand(
    Guid CustomerId,
    decimal Amount,
    string PaymentMode,
    Guid? BranchId = null,
    string? Reference = null,
    string? Notes = null,
    IReadOnlyList<PaymentAllocationLineInput>? Allocations = null,
    bool AutoAllocateFifo = false,
    Guid? FifoBranchId = null,
    Guid? PaymentAccountId = null) : IRequest<RecordCustomerAccountPaymentResult>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "pos:checkout";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"customers.payment:{CustomerId}";
    public bool IdempotencyRequired => true;
}

public record RecordCustomerAccountPaymentResult(
    Guid PaymentId,
    Guid CustomerId,
    Guid BranchId,
    decimal Amount,
    decimal AllocatedAmount,
    decimal UnallocatedAmount,
    decimal ConsolidatedBalance,
    Guid? AllocationBatchId,
    IReadOnlyList<CustomerPaymentAllocationDto> Allocations);
