using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Inventory.Damaged;

public static class DamagedStockAction
{
    /// <summary>Moves units from sellable stock into damaged stock (qtyDelta must be &gt; 0).</summary>
    public const string MoveFromSellable = "MoveFromSellable";

    /// <summary>Directly adjusts damaged stock (+qty adds damaged units, -qty writes off damaged units).</summary>
    public const string AdjustDamaged = "AdjustDamaged";

    public static readonly IReadOnlyList<string> All = new[] { MoveFromSellable, AdjustDamaged };
}

public record RecordDamagedStockCommand(
    Guid ProductId,
    decimal QtyDelta,
    string Reason,
    string Action = DamagedStockAction.MoveFromSellable,
    Guid? ProductVariantId = null,
    IReadOnlyList<string>? SerialNumbers = null,
    string? Unit = null)
    : IRequest<RecordDamagedStockResult>, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "inventory:adjustments";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"inventory.damaged:{ProductId}";
    public bool IdempotencyRequired => true;
}

public record RecordDamagedStockResult(decimal NewStockQty, decimal NewDamagedQty);
