using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Suppliers.RecordTransaction;

public record RecordSupplierTransactionCommand(
    Guid SupplierId,
    string Type,
    decimal Amount,
    string? PaymentMode = null,
    string? ReferenceNo = null,
    DateOnly TxnDate = default,
    string? Notes = null,
    Guid? PaymentAccountId = null,
    Guid? ApprovalRequestId = null) : IRequest<Guid>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "purchases:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"suppliers.transaction:{SupplierId}";
    public bool IdempotencyRequired => false;
}
