using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.Transfers.DispatchTransfer;

public class DispatchTransferHandler : IRequestHandler<DispatchTransferCommand>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IInventoryStockService _stockService;
    private readonly IBusinessClock _clock;

    public DispatchTransferHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IInventoryStockService stockService,
        IBusinessClock clock)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _stockService = stockService;
        _clock = clock;
    }

    public async Task Handle(DispatchTransferCommand request, CancellationToken ct)
    {
        var currentBranchId = _branchContext.CurrentBranchId!.Value;

        var transfer = await _db.Set<InventoryTransfer>()
            .FirstOrDefaultAsync(t => t.Id == request.TransferId, ct);

        if (transfer is null)
            throw new DomainException("transfer_not_found", $"Transfer '{request.TransferId}' was not found.");

        if (transfer.FromBranchId != currentBranchId)
            throw new DomainValidationException("invalid_dispatch_branch", "Only staff at the source branch can dispatch this transfer.");

        var fromCaps = await LocationTypeResolver.LoadAuthoritativeCapabilitiesAsync(_db, _scope.TenantId, transfer.FromBranchId, ct);
        if (!fromCaps.Branch.IsActive)
            throw new DomainValidationException("branch_inactive", $"Location '{fromCaps.Branch.Code}' is inactive.");
        if (!fromCaps.HoldsInventory)
            throw new DomainValidationException("non_inventory_location_not_allowed",
                $"Source location '{fromCaps.Branch.Name}' ({fromCaps.Branch.LocationType}) is not configured to hold inventory.");

        var toCaps = await LocationTypeResolver.LoadAuthoritativeCapabilitiesAsync(_db, _scope.TenantId, transfer.ToBranchId, ct);
        if (!toCaps.Branch.IsActive)
            throw new DomainValidationException("branch_inactive", $"Location '{toCaps.Branch.Code}' is inactive.");
        if (!toCaps.HoldsInventory)
            throw new DomainValidationException("non_inventory_location_not_allowed",
                $"Destination location '{toCaps.Branch.Name}' ({toCaps.Branch.LocationType}) is not configured to hold inventory.");

        if (transfer.ImeiIds is { Length: > 0 })
        {
            var targetIds = transfer.ImeiIds.ToList();
            var imeis = await _db.Set<InventoryImei>()
                .Where(i => i.TenantId == _scope.TenantId && i.BranchId == transfer.FromBranchId && targetIds.Contains(i.Id))
                .ToListAsync(ct);

            if (imeis.Count != targetIds.Count)
                throw new DomainValidationException("imei_not_found", "One or more IMEIs on this transfer were not found at the source branch.");

            foreach (var imei in imeis)
            {
                imei.MarkInTransit();
            }
        }

        var pooledCost = await _stockService.GetPooledAverageCostAsync(
            transfer.ProductId, transfer.ProductVariantId, ct, transfer.FromBranchId);

        transfer.Dispatch(_scope.UserId, _clock.UtcNow, pooledCost);

        await _stockService.DispatchTransferStockAsync(
            transfer.FromBranchId,
            transfer.ProductId,
            transfer.Qty,
            "Transfer",
            transfer.Id.ToString(),
            ct,
            transfer.ProductVariantId);

        await _db.SaveChangesAsync(ct);
    }
}
