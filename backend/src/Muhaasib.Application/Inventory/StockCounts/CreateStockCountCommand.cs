using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Inventory.StockCounts;

public record CreateStockCountLineInput(
    Guid ProductId,
    Guid? ProductVariantId,
    int CountedQty,
    string? Notes = null);

public record CreateStockCountCommand(
    string? Notes = null,
    bool SnapshotAllBranchItems = true,
    IReadOnlyList<CreateStockCountLineInput>? Lines = null)
    : IRequest<StockCountSessionDto>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "inventory:adjustments";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "inventory.counts.create";
    public bool IdempotencyRequired => false;
}
