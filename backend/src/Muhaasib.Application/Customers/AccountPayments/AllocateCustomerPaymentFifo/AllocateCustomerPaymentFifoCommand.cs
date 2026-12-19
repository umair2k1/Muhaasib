using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers.AccountPayments.AllocateCustomerPayment;

namespace Muhaasib.Application.Customers.AccountPayments.AllocateCustomerPaymentFifo;

public record AllocateCustomerPaymentFifoCommand(
    Guid CustomerId,
    Guid PaymentId,
    Guid? BranchId = null,
    string? Notes = null) : IRequest<AllocateCustomerPaymentResult>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "pos:checkout";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"customers.payment.allocate_fifo:{PaymentId}";
    public bool IdempotencyRequired => true;
}
