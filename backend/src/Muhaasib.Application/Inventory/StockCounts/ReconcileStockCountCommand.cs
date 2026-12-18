using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Inventory.StockCounts;

public record ReconcileStockCountCommand(Guid SessionId)
    : IRequest<StockCountSessionDto>, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "inventory:adjustments";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"inventory.counts.reconcile:{SessionId}";
    public bool IdempotencyRequired => false;
}
