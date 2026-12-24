using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.Transfers.GetTransferById;

public class GetTransferByIdHandler : IRequestHandler<GetTransferByIdQuery, InventoryTransferDetailDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetTransferByIdHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<InventoryTransferDetailDto> Handle(GetTransferByIdQuery request, CancellationToken ct)
    {
        var transfer = await _db.Set<InventoryTransfer>()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.TenantId == _scope.TenantId && t.Id == request.TransferId, ct);

        if (transfer is null)
            throw new DomainException("transfer_not_found", $"Transfer '{request.TransferId}' was not found.");

        if (!_scope.AllBranches
            && !_scope.HasBranchAccess(transfer.FromBranchId)
            && !_scope.HasBranchAccess(transfer.ToBranchId))
        {
            throw new DomainException("forbidden", "You do not have access to this transfer.");
        }

        var productName = await _db.Set<Product>()
            .AsNoTracking()
            .Where(p => p.TenantId == _scope.TenantId && p.Id == transfer.ProductId)
            .Select(p => p.Name)
            .FirstOrDefaultAsync(ct);

        var receipts = await _db.Set<InventoryTransferReceipt>()
            .AsNoTracking()
            .Where(r => r.TenantId == _scope.TenantId && r.TransferId == transfer.Id)
            .OrderBy(r => r.ReceivedAt)
            .Select(r => new TransferReceiptDto(
                r.Id,
                r.BranchId,
                r.ReceivedQty,
                r.DamagedQty,
                r.ShortQty,
                r.Notes,
                r.ReceivedBy,
                r.ReceivedAt))
            .ToListAsync(ct);

        var discrepancies = await _db.Set<InventoryTransferDiscrepancy>()
            .AsNoTracking()
            .Where(d => d.TenantId == _scope.TenantId && d.TransferId == transfer.Id)
            .OrderBy(d => d.RecordedAt)
            .Select(d => new TransferDiscrepancyDto(
                d.Id,
                d.TransferReceiptId,
                d.DiscrepancyType,
                d.Qty,
                d.UnitCost,
                d.Reason,
                d.RecordedBy,
                d.RecordedAt))
            .ToListAsync(ct);

        IReadOnlyList<TransferImeiDto>? imeis = null;
        if (transfer.ImeiIds is { Length: > 0 })
        {
            var targetIds = transfer.ImeiIds.ToList();
            var isTransferInTransit = TransferStatus.IsInTransit(transfer.Status);
            // Match ReceiveTransferHandler's transfer-scoped outstanding IMEI predicate so
            // units already received and re-dispatched from another branch are excluded.
            imeis = await _db.Set<InventoryImei>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(i => i.TenantId == _scope.TenantId && targetIds.Contains(i.Id))
                .OrderBy(i => i.Imei)
                .Select(i => new TransferImeiDto(
                    i.Id,
                    i.Imei,
                    i.Status,
                    isTransferInTransit && i.BranchId == transfer.FromBranchId && i.Status == ImeiStatus.InTransit))
                .ToListAsync(ct);
        }

        return new InventoryTransferDetailDto(
            transfer.Id,
            transfer.FromBranchId,
            transfer.ToBranchId,
            transfer.ProductId,
            transfer.ProductVariantId,
            productName,
            transfer.Qty,
            transfer.ReceivedQty,
            transfer.DamagedQty,
            transfer.ShortQty,
            transfer.RemainingInTransitQty,
            transfer.UnitCost,
            transfer.Status,
            transfer.CreatedBy,
            transfer.CreatedAt,
            transfer.DispatchedBy,
            transfer.DispatchedAt,
            transfer.ReceivedBy,
            transfer.ReceivedAt,
            transfer.ClosedBy,
            transfer.ClosedAt,
            transfer.CloseReason,
            receipts,
            discrepancies,
            imeis);
    }
}
