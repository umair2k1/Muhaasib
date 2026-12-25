using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Inventory.Adjustments;

public record AdjustStockCommand(Guid ProductId, decimal QtyDelta, string Reason, Guid? ProductVariantId = null, string? Unit = null)
    : IRequest<AdjustStockResult>, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "inventory:adjustments";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"inventory.adjust:{ProductId}";
    public bool IdempotencyRequired => false;
}

public record AdjustStockResult(decimal NewStockQty);
