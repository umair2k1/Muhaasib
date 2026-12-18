using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Inventory.Transfers.ReceiveTransfer;

namespace Muhaasib.Application.Inventory.Transfers.CloseTransferDiscrepancy;

public record CloseTransferDiscrepancyCommand(
    Guid TransferId,
    string Reason)
    : IRequest<ReceiveTransferResultDto>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "inventory:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"inventory.transfer_close_discrepancy:{TransferId}";
    public bool IdempotencyRequired => false;
}
