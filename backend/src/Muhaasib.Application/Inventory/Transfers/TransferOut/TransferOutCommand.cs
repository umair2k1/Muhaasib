using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Inventory.Transfers.TransferOut;

public record TransferOutCommand(
    Guid ToBranchId,
    Guid ProductId,
    decimal Qty,
    IReadOnlyList<string>? ImeiStrings = null,
    Guid? ProductVariantId = null,
    bool DispatchImmediately = true,
    string? Unit = null) : IRequest<Guid>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "inventory:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "inventory.transfer_out";
    public bool IdempotencyRequired => false;
}
