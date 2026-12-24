using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Inventory.Transfers.GetPendingTransfers;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.Transfers.GetTransfers;

public class GetTransfersHandler : IRequestHandler<GetTransfersQuery, PagedResult<InventoryTransferDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;

    public GetTransfersHandler(IAppDbContext db, IAccessScope scope, IBranchContext branchContext)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
    }

    public async Task<PagedResult<InventoryTransferDto>> Handle(GetTransfersQuery request, CancellationToken ct)
    {
        var direction = string.IsNullOrWhiteSpace(request.Direction)
            ? "all"
            : request.Direction.Trim().ToLowerInvariant();

        if (direction is not ("all" or "incoming" or "outgoing"))
        {
            throw new DomainValidationException(
                "invalid_transfer_direction",
                $"Unknown transfer direction '{request.Direction}'. Expected 'all', 'incoming', or 'outgoing'.");
        }

        if (request.BranchId.HasValue && !_scope.HasBranchAccess(request.BranchId.Value))
        {
            throw new DomainException("forbidden", "You do not have access to this branch.");
        }

        var query = _db.Set<InventoryTransfer>()
            .AsNoTracking()
            .Where(t => t.TenantId == _scope.TenantId);

        if (request.BranchId.HasValue)
        {
            var branchId = request.BranchId.Value;
            query = direction switch
            {
                "incoming" => query.Where(t => t.ToBranchId == branchId),
                "outgoing" => query.Where(t => t.FromBranchId == branchId),
                _ => query.Where(t => t.FromBranchId == branchId || t.ToBranchId == branchId)
            };
        }
        else if (direction is "incoming" or "outgoing")
        {
            var currentBranchId = _branchContext.CurrentBranchId;
            if (!currentBranchId.HasValue)
            {
                throw new DomainValidationException(
                    "branch_required",
                    "Select a branch or pass branchId when filtering transfers by direction.");
            }
            if (!_scope.HasBranchAccess(currentBranchId.Value))
            {
                throw new DomainException("forbidden", "You do not have access to this branch.");
            }
            query = direction == "incoming"
                ? query.Where(t => t.ToBranchId == currentBranchId.Value)
                : query.Where(t => t.FromBranchId == currentBranchId.Value);
        }
        else if (!_scope.AllBranches)
        {
            var allowedBranches = _scope.BranchIds;
            query = query.Where(t => allowedBranches.Contains(t.FromBranchId) || allowedBranches.Contains(t.ToBranchId));
        }

        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            var trimmedStatus = request.Status.Trim();
            if (!TransferStatus.IsValid(trimmedStatus))
            {
                throw new DomainValidationException(
                    "invalid_transfer_status",
                    $"Unknown transfer status '{trimmedStatus}'.");
            }
            query = query.Where(t => t.Status == trimmedStatus);
        }

        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 50 : Math.Min(request.PageSize, 100);
        var totalCount = await query.CountAsync(ct);
        var offset = (long)(page - 1) * pageSize;

        if (totalCount == 0 || offset >= totalCount)
        {
            return new PagedResult<InventoryTransferDto>(
                Array.Empty<InventoryTransferDto>(), totalCount, page, pageSize);
        }

        var rows = await (
            from t in query
            join p in _db.Set<Product>().AsNoTracking().Where(x => x.TenantId == _scope.TenantId)
                on t.ProductId equals p.Id into productGroup
            from p in productGroup.DefaultIfEmpty()
            orderby t.CreatedAt descending, t.Id descending
            select new
            {
                Transfer = t,
                ProductName = p != null ? p.Name : null
            }
        )
            .Skip((int)offset)
            .Take(pageSize)
            .ToListAsync(ct);

        var items = rows.Select(x => new InventoryTransferDto(
            x.Transfer.Id,
            x.Transfer.FromBranchId,
            x.Transfer.ToBranchId,
            x.Transfer.ProductId,
            x.ProductName,
            x.Transfer.Qty,
            x.Transfer.Status,
            null,
            x.Transfer.CreatedAt,
            x.Transfer.ReceivedQty,
            x.Transfer.DamagedQty,
            x.Transfer.ShortQty,
            x.Transfer.RemainingInTransitQty,
            x.Transfer.UnitCost,
            x.Transfer.DispatchedAt
        )).ToList();

        return new PagedResult<InventoryTransferDto>(items, totalCount, page, pageSize);
    }
}
