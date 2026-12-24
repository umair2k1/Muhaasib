using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Inventory.Transfers.GetPendingTransfers;

namespace Muhaasib.Application.Inventory.Transfers.GetTransfers;

public record GetTransfersQuery(
    string? Status = null,
    string? Direction = null,
    Guid? BranchId = null,
    int Page = 1,
    int PageSize = 50) : IRequest<PagedResult<InventoryTransferDto>>, IRequiresPermission, IReadOnlyRequest
{
    public string RequiredPermission => "inventory:manage";
}
