using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Sales.VoidSale;

public record VoidSaleCommand(
    Guid SaleId,
    string Reason,
    Guid? ReturnBranchId = null) : IRequest, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "sales:void";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"sales.void:{SaleId}";
    public bool IdempotencyRequired => false;
}
