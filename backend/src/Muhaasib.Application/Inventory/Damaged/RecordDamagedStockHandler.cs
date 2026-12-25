using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.Damaged;

public class RecordDamagedStockHandler : IRequestHandler<RecordDamagedStockCommand, RecordDamagedStockResult>
{
    private readonly IInventoryStockService _stockService;
    private readonly IBranchContext _branchContext;
    private readonly IAuditWriter _audit;
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public RecordDamagedStockHandler(
        IInventoryStockService stockService,
        IBranchContext branchContext,
        IAuditWriter audit,
        IAppDbContext db,
        IAccessScope scope)
    {
        _stockService = stockService;
        _branchContext = branchContext;
        _audit = audit;
        _db = db;
        _scope = scope;
    }

    public async Task<RecordDamagedStockResult> Handle(RecordDamagedStockCommand request, CancellationToken ct)
    {
        var branchId = _branchContext.CurrentBranchId!.Value;
        var branchCaps = await LocationTypeResolver.LoadAuthoritativeCapabilitiesAsync(_db, _scope.TenantId, branchId, ct);
        if (!branchCaps.Branch.IsActive)
            throw new DomainValidationException("branch_inactive", $"Location '{branchCaps.Branch.Code}' is inactive.");
        if (!branchCaps.HoldsInventory)
            throw new DomainValidationException(
                "non_inventory_location_not_allowed",
                $"Location '{branchCaps.Branch.Name}' ({branchCaps.Branch.LocationType}) is not configured to hold inventory.");

        var product = await _db.Set<Product>()
            .AsNoTracking()
            .Where(p => p.TenantId == _scope.TenantId && p.Id == request.ProductId)
            .Select(p => new { p.Id, p.IsSerialized })
            .FirstOrDefaultAsync(ct)
            ?? throw new DomainValidationException("product_not_found", "Product not found.");

        if (request.ProductVariantId.HasValue)
        {
            var variantExists = await _db.Set<ProductVariant>()
                .AsNoTracking()
                .AnyAsync(v => v.TenantId == _scope.TenantId
                    && v.Id == request.ProductVariantId.Value
                    && v.ProductId == request.ProductId, ct);
            if (!variantExists)
                throw new DomainValidationException("variant_not_found", "Product variant not found for the given product.");
        }

        var refId = Guid.NewGuid().ToString();
        var baseDelta = await UomResolutionHelper.ConvertSignedDeltaToBaseAsync(
            _db, _scope.TenantId, request.ProductId, request.ProductVariantId,
            request.QtyDelta, request.Unit, ct);

        if (string.Equals(request.Action, DamagedStockAction.MoveFromSellable, StringComparison.Ordinal))
        {
            if (product.IsSerialized && (request.SerialNumbers is null || request.SerialNumbers.Count != baseDelta))
                throw new DomainValidationException("imei_count_mismatch",
                    $"Serialized product requires exactly {baseDelta} serial/IMEI number(s) when moving to damaged stock.");

            await _stockService.MoveStockToDamagedAsync(
                branchId, request.ProductId, baseDelta, "DamagedStock", refId, ct,
                request.ProductVariantId, request.SerialNumbers);
        }
        else
        {
            await _stockService.AdjustDamagedStockAsync(
                branchId, request.ProductId, baseDelta, "DamagedStock", refId, ct, request.ProductVariantId);
        }

        await _audit.WriteAsync(
            branchId,
            "inventory.damaged_recorded",
            "Product",
            request.ProductId.ToString(),
            new { RefId = refId, request.Action, QtyDelta = baseDelta, request.Reason, request.ProductVariantId, EnteredQtyDelta = request.QtyDelta, EnteredUnit = request.Unit },
            ct);

        await _db.SaveChangesAsync(ct);

        var row = await _db.Set<BranchInventory>()
            .AsNoTracking()
            .Where(bi => bi.TenantId == _scope.TenantId
                && bi.BranchId == branchId
                && bi.ProductId == request.ProductId
                && bi.ProductVariantId == request.ProductVariantId)
            .Select(bi => new { bi.StockQty, bi.DamagedQty })
            .FirstAsync(ct);

        return new RecordDamagedStockResult(row.StockQty, row.DamagedQty);
    }
}
