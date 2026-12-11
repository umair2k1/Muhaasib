using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Inventory.Adjustments;

public record AdjustStockCommand(Guid ProductId, int QtyDelta, string Reason)
    : IRequest<AdjustStockResult>, IHighImpactOperation
{
    public string RequiredPermission => "inventory:adjustments";
}

public record AdjustStockResult(int NewStockQty);
