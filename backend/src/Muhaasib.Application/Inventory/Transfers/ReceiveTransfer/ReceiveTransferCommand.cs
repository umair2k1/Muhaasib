using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Inventory.Transfers.ReceiveTransfer;

public record ReceiveTransferResultDto(
    bool Success,
    Guid TransferId,
    Guid? ReceiptId,
    string Status,
    int ReceivedQty,
    int DamagedQty,
    int ShortQty,
    int RemainingInTransitQty);

public record ReceiveTransferCommand(
    Guid TransferId,
    int? ReceivedQty = null,
    int DamagedQty = 0,
    int ShortQty = 0,
    bool CloseRemainderAsShortage = false,
    string? DiscrepancyReason = null,
    string? Notes = null,
    IReadOnlyList<string>? ReceivedImeiStrings = null,
    IReadOnlyList<string>? DamagedImeiStrings = null,
    IReadOnlyList<string>? ShortImeiStrings = null)
    : IRequest<ReceiveTransferResultDto>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "inventory:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"inventory.transfer_receive:{TransferId}";
    public bool IdempotencyRequired => ReceivedQty.HasValue || DamagedQty > 0 || ShortQty > 0 || CloseRemainderAsShortage;
}
