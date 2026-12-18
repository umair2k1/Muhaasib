using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Inventory.StockCounts;

public record UpsertStockCountLinesCommand(
    Guid SessionId,
    IReadOnlyList<CreateStockCountLineInput> Lines)
    : IRequest<StockCountSessionDto>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "inventory:adjustments";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"inventory.counts.lines:{SessionId}";
    public bool IdempotencyRequired => false;
}
