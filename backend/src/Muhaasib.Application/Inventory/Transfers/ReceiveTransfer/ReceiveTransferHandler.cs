using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.Transfers.ReceiveTransfer;

public class ReceiveTransferHandler : IRequestHandler<ReceiveTransferCommand, ReceiveTransferResultDto>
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

    public async Task<ReceiveTransferResultDto> Handle(ReceiveTransferCommand request, CancellationToken ct)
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

        if (transfer.Status == TransferStatus.Draft)
        {
            throw new DomainValidationException("transfer_not_dispatched",
                "This transfer has not been dispatched yet.");
        }

        if (!TransferStatus.IsInTransit(transfer.Status))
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

        decimal receivedQty;
        decimal damagedQty = request.DamagedQty;
        decimal shortQty = request.ShortQty;

        if (request.ReceivedQty is null && damagedQty == 0m && shortQty == 0m && !request.CloseRemainderAsShortage)
        {
            receivedQty = transfer.RemainingInTransitQty;
        }
        else
        {
            receivedQty = request.ReceivedQty ?? 0m;
            if (request.CloseRemainderAsShortage)
            {
                var remainder = transfer.RemainingInTransitQty - receivedQty - damagedQty - shortQty;
                if (remainder > 0m)
                {
                    shortQty += remainder;
                }
            }
        }

        if ((damagedQty > 0m || shortQty > 0m) && string.IsNullOrWhiteSpace(request.DiscrepancyReason))
        {
            throw new DomainValidationException("discrepancy_reason_required",
                "A reason is required when recording damaged or short stock.");
        }

        var now = _clock.UtcNow;
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext);

        transfer.RecordReceipt(receivedQty, damagedQty, shortQty, _scope.UserId, now, deviceId, operationId, request.DiscrepancyReason);

        var totalProcessed = receivedQty + damagedQty + shortQty;
        await _stockService.ReleaseInTransitStockAsync(
            transfer.FromBranchId,
            transfer.ProductId,
            totalProcessed,
            ct,
            transfer.ProductVariantId);

        var unitCost = transfer.UnitCost > 0m ? transfer.UnitCost : (decimal?)null;

        if (receivedQty > 0)
        {
            await _stockService.IncreaseStockAsync(
                currentBranchId,
                transfer.ProductId,
                receivedQty,
                unitCost,
                MovementType.TransferIn,
                "Transfer",
                transfer.Id.ToString(),
                ct,
                transfer.ProductVariantId);
        }

        if (damagedQty > 0)
        {
            await _stockService.IncreaseDamagedStockAsync(
                currentBranchId,
                transfer.ProductId,
                damagedQty,
                unitCost,
                "Transfer",
                transfer.Id.ToString(),
                ct,
                transfer.ProductVariantId);
        }

        if (shortQty > 0)
        {
            await _stockService.AdjustCostPoolQuantityOnlyAsync(
                transfer.ProductId,
                transfer.ProductVariantId,
                -shortQty,
                ct);
        }

        await UpdateTransferImeisAsync(transfer, currentBranchId, receivedQty, damagedQty, shortQty, request, ct);

        var receipt = InventoryTransferReceipt.Create(
            _scope.TenantId,
            transfer.Id,
            currentBranchId,
            receivedQty,
            damagedQty,
            shortQty,
            request.Notes,
            _scope.UserId,
            now,
            deviceId,
            operationId);
        await _db.Set<InventoryTransferReceipt>().AddAsync(receipt, ct);

        if (damagedQty > 0)
        {
            var damagedDiscrepancy = InventoryTransferDiscrepancy.Create(
                _scope.TenantId,
                transfer.Id,
                receipt.Id,
                transfer.FromBranchId,
                transfer.ToBranchId,
                transfer.ProductId,
                transfer.ProductVariantId,
                TransferDiscrepancyType.Damaged,
                damagedQty,
                transfer.UnitCost,
                request.DiscrepancyReason!,
                _scope.UserId,
                now,
                deviceId,
                operationId);
            await _db.Set<InventoryTransferDiscrepancy>().AddAsync(damagedDiscrepancy, ct);
        }

        if (shortQty > 0)
        {
            var shortDiscrepancy = InventoryTransferDiscrepancy.Create(
                _scope.TenantId,
                transfer.Id,
                receipt.Id,
                transfer.FromBranchId,
                transfer.ToBranchId,
                transfer.ProductId,
                transfer.ProductVariantId,
                TransferDiscrepancyType.Shortage,
                shortQty,
                transfer.UnitCost,
                request.DiscrepancyReason!,
                _scope.UserId,
                now,
                deviceId,
                operationId);
            await _db.Set<InventoryTransferDiscrepancy>().AddAsync(shortDiscrepancy, ct);
        }

        await _db.SaveChangesAsync(ct);

        return new ReceiveTransferResultDto(
            true,
            transfer.Id,
            receipt.Id,
            transfer.Status,
            transfer.ReceivedQty,
            transfer.DamagedQty,
            transfer.ShortQty,
            transfer.RemainingInTransitQty);
    }

    private async Task UpdateTransferImeisAsync(
        InventoryTransfer transfer,
        Guid currentBranchId,
        decimal receivedQty,
        decimal damagedQty,
        decimal shortQty,
        ReceiveTransferCommand request,
        CancellationToken ct)
    {
        if (transfer.ImeiIds is not { Length: > 0 })
            return;

        var targetIds = transfer.ImeiIds.ToList();
        var imeis = await _db.Set<InventoryImei>()
            .IgnoreQueryFilters()
            .Where(i => i.TenantId == _scope.TenantId
                     && i.BranchId == transfer.FromBranchId
                     && targetIds.Contains(i.Id)
                     && i.Status == ImeiStatus.InTransit)
            .ToListAsync(ct);

        var hasExplicitImeis = (request.ReceivedImeiStrings is { Count: > 0 })
            || (request.DamagedImeiStrings is { Count: > 0 })
            || (request.ShortImeiStrings is { Count: > 0 });

        var isUnambiguousFullGoodReceipt = damagedQty == 0
            && shortQty == 0
            && transfer.RemainingInTransitQty == 0
            && transfer.DamagedQty == 0
            && transfer.ShortQty == 0
            && !hasExplicitImeis;

        if (isUnambiguousFullGoodReceipt)
        {
            foreach (var imei in imeis)
            {
                imei.CompleteTransferIn(currentBranchId);
                _db.Set<InventoryImei>().Update(imei);
            }
            return;
        }

        var imeiByCode = imeis.ToDictionary(i => i.Imei, StringComparer.OrdinalIgnoreCase);
        var seenImeis = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        ApplyImeiOutcome(request.ReceivedImeiStrings, receivedQty, "received", imeiByCode, seenImeis,
            imei => imei.CompleteTransferIn(currentBranchId));
        ApplyImeiOutcome(request.DamagedImeiStrings, damagedQty, "damaged", imeiByCode, seenImeis,
            imei => imei.MarkDamaged(currentBranchId));
        ApplyImeiOutcome(request.ShortImeiStrings, shortQty, "short", imeiByCode, seenImeis,
            imei => imei.MarkShortage(currentBranchId));
    }

    private void ApplyImeiOutcome(
        IReadOnlyList<string>? codes,
        decimal expectedQty,
        string outcomeLabel,
        Dictionary<string, InventoryImei> imeiByCode,
        HashSet<string> seenImeis,
        Action<InventoryImei> transition)
    {
        var actualCount = codes?.Count ?? 0;
        if (actualCount != expectedQty)
            throw new DomainValidationException("imei_count_mismatch",
                $"Serialized transfer requires {expectedQty} {outcomeLabel} IMEI(s), but {actualCount} were provided.");

        if (codes is null || codes.Count == 0)
            return;

        foreach (var rawCode in codes)
        {
            if (string.IsNullOrWhiteSpace(rawCode))
                throw new DomainValidationException("invalid_imei", "IMEI code cannot be null or empty.");
            var code = rawCode.Trim();
            if (!seenImeis.Add(code))
                throw new DomainValidationException("duplicate_imei_in_receipt",
                    $"IMEI {code} was specified more than once in this receipt.");
            if (!imeiByCode.TryGetValue(code, out var imei))
                throw new DomainValidationException("imei_not_found",
                    $"IMEI {code} is not in transit on this transfer.");
            transition(imei);
            _db.Set<InventoryImei>().Update(imei);
        }
    }
}
