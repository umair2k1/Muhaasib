using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Inventory.Transfers.GetPendingTransfers;

public record InventoryTransferDto(
    Guid Id,
    Guid FromBranchId,
    Guid ToBranchId,
    Guid ProductId,
    string? ProductName,
    decimal Qty,
    string Status,
    IReadOnlyList<string>? Imeis,
    DateTimeOffset CreatedAt,
    decimal ReceivedQty = 0,
    decimal DamagedQty = 0,
    decimal ShortQty = 0,
    decimal RemainingInTransitQty = 0,
    decimal UnitCost = 0m,
    DateTimeOffset? DispatchedAt = null);

public record GetPendingTransfersQuery : IRequest<IReadOnlyList<InventoryTransferDto>>, IRequiresPermission, IReadOnlyRequest
{
    public string RequiredPermission => "inventory:manage";
}
