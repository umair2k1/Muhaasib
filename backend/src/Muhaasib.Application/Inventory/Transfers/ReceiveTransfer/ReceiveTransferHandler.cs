using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.Transfers.ReceiveTransfer;

public class ReceiveTransferHandler : IRequestHandler<ReceiveTransferCommand>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IInventoryStockService _stockService;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public ReceiveTransferHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IInventoryStockService stockService,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _stockService = stockService;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task Handle(ReceiveTransferCommand request, CancellationToken ct)
    {
        var currentBranchId = _branchContext.CurrentBranchId!.Value;

        var transfer = await _db.Set<InventoryTransfer>()
            .FirstOrDefaultAsync(t => t.Id == request.TransferId, ct);

        if (transfer is null)
        {
            throw new DomainException("transfer_not_found", $"Transfer '{request.TransferId}' was not found.");
        }

        if (transfer.ToBranchId != currentBranchId)
        {
            throw new DomainValidationException("invalid_receiving_branch",
                "Only staff at the destination branch can receive this transfer.");
        }

        if (transfer.Status != TransferStatus.Pending)
        {
            throw new DomainValidationException("transfer_already_received",
                "This transfer has already been received.");
        }

        var destCaps = await LocationTypeResolver.LoadAuthoritativeCapabilitiesAsync(_db, _scope.TenantId, currentBranchId, ct);
        if (!destCaps.Branch.IsActive)
            throw new DomainValidationException("branch_inactive", $"Location '{destCaps.Branch.Code}' is inactive.");
        if (!destCaps.HoldsInventory)
            throw new DomainValidationException(
                "non_inventory_location_not_allowed",
                $"Destination location '{destCaps.Branch.Name}' ({destCaps.Branch.LocationType}) is not configured to hold inventory.");

        await _stockService.IncreaseStockAsync(
            currentBranchId,
            transfer.ProductId,
            transfer.Qty,
            transfer.UnitCost > 0m ? transfer.UnitCost : null,
            MovementType.TransferIn,
            "Transfer",
            transfer.Id.ToString(),
            ct,
            transfer.ProductVariantId);

        if (transfer.ImeiIds is { Length: > 0 })
        {
            var targetIds = transfer.ImeiIds.ToList();
            var imeis = await _db.Set<InventoryImei>()
                .IgnoreQueryFilters()
                .Where(i => i.TenantId == _scope.TenantId && targetIds.Contains(i.Id))
                .ToListAsync(ct);

            foreach (var imei in imeis)
            {
                imei.CompleteTransferIn(currentBranchId);
                _db.Set<InventoryImei>().Update(imei);
            }
        }

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext);
        transfer.MarkReceived(_scope.UserId, _clock.UtcNow, deviceId, operationId);

        await _db.SaveChangesAsync(ct);
    }
}
