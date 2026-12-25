using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.Adjustments;

public class AdjustStockHandler : IRequestHandler<AdjustStockCommand, AdjustStockResult>
{
    private readonly IInventoryStockService _stockService;
    private readonly IBranchContext _branchContext;
    private readonly IAuditWriter _audit;
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public AdjustStockHandler(IInventoryStockService stockService, IBranchContext branchContext,
        IAuditWriter audit, IAppDbContext db, IAccessScope scope)
    {
        _stockService = stockService;
        _branchContext = branchContext;
        _audit = audit;
        _db = db;
        _scope = scope;
    }

    public async Task<AdjustStockResult> Handle(AdjustStockCommand request, CancellationToken ct)
    {
        var branchId = _branchContext.CurrentBranchId!.Value;
        var branchCaps = await LocationTypeResolver.LoadAuthoritativeCapabilitiesAsync(_db, _scope.TenantId, branchId, ct);
        if (!branchCaps.Branch.IsActive)
            throw new DomainValidationException("branch_inactive", $"Location '{branchCaps.Branch.Code}' is inactive.");
        if (!branchCaps.HoldsInventory)
            throw new DomainValidationException(
                "non_inventory_location_not_allowed",
                $"Location '{branchCaps.Branch.Name}' ({branchCaps.Branch.LocationType}) is not configured to hold inventory.");
        var refId = Guid.NewGuid().ToString();
        var baseDelta = await UomResolutionHelper.ConvertSignedDeltaToBaseAsync(
            _db, _scope.TenantId, request.ProductId, request.ProductVariantId,
            request.QtyDelta, request.Unit, ct);

        if (baseDelta > 0m)
        {
            await _stockService.IncreaseStockAsync(branchId, request.ProductId, baseDelta,
                null, MovementType.Adjustment, "Adjustment", refId, ct, request.ProductVariantId);
        }
        else
        {
            await _stockService.ReserveAndDecrementStockAsync(branchId, request.ProductId,
                -baseDelta, MovementType.Adjustment, "Adjustment", refId, ct, request.ProductVariantId);
        }

        await _audit.WriteAsync(branchId, "inventory.adjusted", "Product", request.ProductId.ToString(),
            new { RefId = refId, QtyDelta = baseDelta, request.Reason, request.ProductVariantId, EnteredQtyDelta = request.QtyDelta, EnteredUnit = request.Unit }, ct);

        await _db.SaveChangesAsync(ct);

        var newQty = await _db.Set<BranchInventory>()
            .Where(bi => bi.TenantId == _scope.TenantId && bi.BranchId == branchId
                && bi.ProductId == request.ProductId && bi.ProductVariantId == request.ProductVariantId)
            .Select(bi => bi.StockQty)
            .FirstAsync(ct);

        return new AdjustStockResult(newQty);
    }
}
