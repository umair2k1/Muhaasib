using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Inventory.Transfers.ReceiveTransfer;

public record ReceiveTransferCommand(Guid TransferId) : IRequest, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "inventory:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"inventory.transfer_receive:{TransferId}";
    public bool IdempotencyRequired => false;
}
