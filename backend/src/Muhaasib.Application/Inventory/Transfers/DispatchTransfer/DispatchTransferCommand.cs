using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Inventory.Transfers.DispatchTransfer;

public record DispatchTransferCommand(Guid TransferId)
    : IRequest, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "inventory:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"inventory.transfer_dispatch:{TransferId}";
    public bool IdempotencyRequired => false;
}
