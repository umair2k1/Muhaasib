using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Inventory.Transfers.ReceiveTransfer;

public record ReceiveTransferCommand(Guid TransferId) : IRequest, IRequiresPermission, ISerializableRequest
{
    public string RequiredPermission => "inventory:manage";
}
