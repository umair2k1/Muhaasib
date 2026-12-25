using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Inventory.Transfers.GetTransferById;

public record TransferReceiptDto(
    Guid Id,
    Guid BranchId,
    decimal ReceivedQty,
    decimal DamagedQty,
    decimal ShortQty,
    string? Notes,
    Guid ReceivedBy,
    DateTimeOffset ReceivedAt);

public record TransferDiscrepancyDto(
    Guid Id,
    Guid? TransferReceiptId,
    string DiscrepancyType,
    decimal Qty,
    decimal UnitCost,
    string Reason,
    Guid RecordedBy,
    DateTimeOffset RecordedAt);

public record TransferImeiDto(
    Guid Id,
    string Imei,
    string Status,
    bool IsReceivableOnTransfer = false);

public record InventoryTransferDetailDto(
    Guid Id,
    Guid FromBranchId,
    Guid ToBranchId,
    Guid ProductId,
    Guid? ProductVariantId,
    string? ProductName,
    decimal Qty,
    decimal ReceivedQty,
    decimal DamagedQty,
    decimal ShortQty,
    decimal RemainingInTransitQty,
    decimal UnitCost,
    string Status,
    Guid CreatedBy,
    DateTimeOffset CreatedAt,
    Guid? DispatchedBy,
    DateTimeOffset? DispatchedAt,
    Guid? ReceivedBy,
    DateTimeOffset? ReceivedAt,
    Guid? ClosedBy,
    DateTimeOffset? ClosedAt,
    string? CloseReason,
    IReadOnlyList<TransferReceiptDto> Receipts,
    IReadOnlyList<TransferDiscrepancyDto> Discrepancies,
    IReadOnlyList<TransferImeiDto>? Imeis = null);

public record GetTransferByIdQuery(Guid TransferId)
    : IRequest<InventoryTransferDetailDto>, IRequiresPermission, IRepeatableReadRequest
{
    public string RequiredPermission => "inventory:manage";
}
