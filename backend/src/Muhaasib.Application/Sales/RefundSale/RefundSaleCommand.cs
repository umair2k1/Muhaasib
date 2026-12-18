using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Sales.RefundSale;

public record RefundSaleCommand(
    Guid SaleId,
    IReadOnlyList<Guid>? SaleItemIds,
    string Reason,
    decimal RefundAmount,
    Guid? ReturnBranchId = null,
    IReadOnlyList<Guid>? DamagedSaleItemIds = null
) : IRequest, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "sales:refund";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"sales.refund:{SaleId}";
    public bool IdempotencyRequired => false;
}
