using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.Transfers.TransferOut;

public class TransferOutHandler : IRequestHandler<TransferOutCommand, Guid>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IInventoryStockService _stockService;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public TransferOutHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IInventoryStockService stockService,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _stockService = stockService;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<Guid> Handle(TransferOutCommand request, CancellationToken ct)
    {
        var fromBranchId = _branchContext.CurrentBranchId!.Value;

        if (request.ToBranchId == fromBranchId)
        {
            throw new DomainValidationException("invalid_transfer_destination", "Cannot transfer to the same branch.");
        }

        var fromCaps = await LocationTypeResolver.LoadAuthoritativeCapabilitiesAsync(_db, _scope.TenantId, fromBranchId, ct);
        if (!fromCaps.Branch.IsActive)
            throw new DomainValidationException("branch_inactive", $"Location '{fromCaps.Branch.Code}' is inactive.");
        if (!fromCaps.HoldsInventory)
            throw new DomainValidationException(
                "non_inventory_location_not_allowed",
                $"Source location '{fromCaps.Branch.Name}' ({fromCaps.Branch.LocationType}) is not configured to hold inventory.");

        var toCaps = await LocationTypeResolver.LoadAuthoritativeCapabilitiesAsync(_db, _scope.TenantId, request.ToBranchId, ct);
        if (!toCaps.Branch.IsActive)
            throw new DomainValidationException("branch_inactive", $"Location '{toCaps.Branch.Code}' is inactive.");
        if (!toCaps.HoldsInventory)
            throw new DomainValidationException(
                "non_inventory_location_not_allowed",
                $"Destination location '{toCaps.Branch.Name}' ({toCaps.Branch.LocationType}) is not configured to hold inventory.");

        var convertedQty = await UomResolutionHelper.ConvertToBaseAsync(
            _db, _scope.TenantId, request.ProductId, request.ProductVariantId,
            request.Qty, request.Unit, allowZero: false, fieldName: "Transfer quantity", ct: ct);
        var baseQty = convertedQty.BaseQty;

        var imeiIds = new List<Guid>();
        var seenImeiIds = new HashSet<Guid>();
        if (request.ImeiStrings is { Count: > 0 })
        {
            if (!QuantityRules.IsInteger(baseQty) || request.ImeiStrings.Count != (int)baseQty)
            {
                throw new DomainValidationException(
                    "imei_count_mismatch",
                    $"The number of IMEIs ({request.ImeiStrings.Count}) must exactly match the transfer quantity ({QuantityRules.Format(baseQty)}).");
            }

            foreach (var imeiStr in request.ImeiStrings)
            {
                var trimmedImei = imeiStr?.Trim() ?? string.Empty;
                if (trimmedImei.Length == 0)
                {
                    throw new DomainValidationException("invalid_imei", "IMEI cannot be empty.");
                }

                var imeiRow = await _db.Set<InventoryImei>()
                    .Where(i => i.TenantId == _scope.TenantId && i.BranchId == fromBranchId && i.Imei == trimmedImei)
                    .OrderByDescending(i => i.CreatedAt)
                    .FirstOrDefaultAsync(ct);

                if (imeiRow is null)
                {
                    throw new DomainValidationException("imei_not_found", $"IMEI {trimmedImei} was not found at the source branch.");
                }

                if (imeiRow.ProductId != request.ProductId)
                {
                    throw new DomainValidationException(
                        "imei_product_mismatch",
                        $"IMEI {trimmedImei} does not belong to the requested product.");
                }

                if (!seenImeiIds.Add(imeiRow.Id))
                {
                    throw new DomainValidationException("duplicate_imei_in_transfer", $"Duplicate IMEI {trimmedImei} in transfer request.");
                }

                if (imeiRow.Status != ImeiStatus.InStock)
                {
                    throw new DomainValidationException("imei_not_available", $"IMEI {trimmedImei} is not available for transfer (status: {imeiRow.Status}).");
                }

                if (request.DispatchImmediately)
                {
                    imeiRow.MarkInTransit();
                }
                imeiIds.Add(imeiRow.Id);
            }
        }

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext);
        var pooledCost = await _stockService.GetPooledAverageCostAsync(
            request.ProductId, request.ProductVariantId, ct, fromBranchId);

        var imeiArray = imeiIds.Count > 0 ? imeiIds.ToArray() : null;
        var transfer = request.DispatchImmediately
            ? InventoryTransfer.CreatePending(
                _scope.TenantId,
                fromBranchId,
                request.ToBranchId,
                request.ProductId,
                baseQty,
                imeiArray,
                _scope.UserId,
                deviceId: deviceId,
                operationId: operationId,
                productVariantId: request.ProductVariantId,
                unitCost: pooledCost)
            : InventoryTransfer.CreateDraft(
                _scope.TenantId,
                fromBranchId,
                request.ToBranchId,
                request.ProductId,
                baseQty,
                imeiArray,
                _scope.UserId,
                deviceId: deviceId,
                operationId: operationId,
                productVariantId: request.ProductVariantId,
                unitCost: pooledCost);

        await _db.Set<InventoryTransfer>().AddAsync(transfer, ct);

        if (request.DispatchImmediately)
        {
            await _stockService.DispatchTransferStockAsync(
                fromBranchId,
                request.ProductId,
                baseQty,
                "Transfer",
                transfer.Id.ToString(),
                ct,
                productVariantId: request.ProductVariantId);
        }

        await _db.SaveChangesAsync(ct);

        return transfer.Id;
    }
}
