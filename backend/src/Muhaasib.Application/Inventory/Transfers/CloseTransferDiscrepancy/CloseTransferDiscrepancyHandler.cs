using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Inventory.Transfers.ReceiveTransfer;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.Transfers.CloseTransferDiscrepancy;

public class CloseTransferDiscrepancyHandler : IRequestHandler<CloseTransferDiscrepancyCommand, ReceiveTransferResultDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IInventoryStockService _stockService;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public CloseTransferDiscrepancyHandler(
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

    public async Task<ReceiveTransferResultDto> Handle(CloseTransferDiscrepancyCommand request, CancellationToken ct)
    {
        var currentBranchId = _branchContext.CurrentBranchId!.Value;

        var transfer = await _db.Set<InventoryTransfer>()
            .FirstOrDefaultAsync(t => t.Id == request.TransferId, ct);

        if (transfer is null)
            throw new DomainException("transfer_not_found", $"Transfer '{request.TransferId}' was not found.");

        if (transfer.ToBranchId != currentBranchId && transfer.FromBranchId != currentBranchId)
            throw new DomainValidationException("invalid_receiving_branch",
                "Only staff at the source or destination branch can close this transfer.");

        var now = _clock.UtcNow;
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext);

        var shortQty = transfer.CloseWithDiscrepancy(_scope.UserId, request.Reason, now, deviceId, operationId);

        await _stockService.ReleaseInTransitStockAsync(
            transfer.FromBranchId,
            transfer.ProductId,
            shortQty,
            ct,
            transfer.ProductVariantId);

        await _stockService.AdjustCostPoolQuantityOnlyAsync(
            transfer.ProductId,
            transfer.ProductVariantId,
            -shortQty,
            ct);

        if (transfer.ImeiIds is { Length: > 0 })
        {
            var targetIds = transfer.ImeiIds.ToList();
            var remainingImeis = await _db.Set<InventoryImei>()
                .IgnoreQueryFilters()
                .Where(i => i.TenantId == _scope.TenantId
                         && i.BranchId == transfer.FromBranchId
                         && targetIds.Contains(i.Id)
                         && i.Status == ImeiStatus.InTransit)
                .ToListAsync(ct);

            foreach (var imei in remainingImeis)
            {
                imei.MarkShortage(transfer.ToBranchId);
                _db.Set<InventoryImei>().Update(imei);
            }
        }

        var discrepancy = InventoryTransferDiscrepancy.Create(
            _scope.TenantId,
            transfer.Id,
            null,
            transfer.FromBranchId,
            transfer.ToBranchId,
            transfer.ProductId,
            transfer.ProductVariantId,
            TransferDiscrepancyType.Shortage,
            shortQty,
            transfer.UnitCost,
            request.Reason,
            _scope.UserId,
            now,
            deviceId,
            operationId);
        await _db.Set<InventoryTransferDiscrepancy>().AddAsync(discrepancy, ct);

        await _db.SaveChangesAsync(ct);

        return new ReceiveTransferResultDto(
            true,
            transfer.Id,
            null,
            transfer.Status,
            transfer.ReceivedQty,
            transfer.DamagedQty,
            transfer.ShortQty,
            transfer.RemainingInTransitQty);
    }
}
