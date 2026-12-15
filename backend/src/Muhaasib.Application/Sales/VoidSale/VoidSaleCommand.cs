using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Sales.VoidSale;

public record VoidSaleCommand(
    Guid SaleId,
    string Reason,
    Guid? ReturnBranchId = null) : IRequest, IHighImpactOperation, ISerializableRequest
{
    public string RequiredPermission => "sales:void";
}
