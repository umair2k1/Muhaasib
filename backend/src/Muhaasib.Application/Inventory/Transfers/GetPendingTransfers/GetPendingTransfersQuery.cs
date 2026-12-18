using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Inventory.Transfers.GetPendingTransfers;

public record InventoryTransferDto(
    Guid Id,
    Guid FromBranchId,
    Guid ToBranchId,
    Guid ProductId,
    string? ProductName,
    int Qty,
    string Status,
    IReadOnlyList<string>? Imeis,
    DateTimeOffset CreatedAt,
    int ReceivedQty = 0,
    int DamagedQty = 0,
    int ShortQty = 0,
    int RemainingInTransitQty = 0,
    decimal UnitCost = 0m,
    DateTimeOffset? DispatchedAt = null);

public record GetPendingTransfersQuery : IRequest<IReadOnlyList<InventoryTransferDto>>, IRequiresPermission, IReadOnlyRequest
{
    public string RequiredPermission => "inventory:manage";
}
