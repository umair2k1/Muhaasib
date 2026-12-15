using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Sales.RefundSale;

public record RefundSaleCommand(
    Guid SaleId,
    IReadOnlyList<Guid>? SaleItemIds,
    string Reason,
    decimal RefundAmount,
    Guid? ReturnBranchId = null
) : IRequest, IHighImpactOperation, ISerializableRequest
{
    public string RequiredPermission => "sales:refund";
}
