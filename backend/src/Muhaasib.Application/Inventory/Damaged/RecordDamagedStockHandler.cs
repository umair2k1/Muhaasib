using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Tenancy.LocationTypes;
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

        var refId = Guid.NewGuid().ToString();

        if (string.Equals(request.Action, DamagedStockAction.MoveFromSellable, StringComparison.Ordinal))
        {
            await _stockService.MoveStockToDamagedAsync(
                branchId, request.ProductId, request.QtyDelta, "DamagedStock", refId, ct, request.ProductVariantId);
        }
        else
        {
            await _stockService.AdjustDamagedStockAsync(
                branchId, request.ProductId, request.QtyDelta, "DamagedStock", refId, ct, request.ProductVariantId);
        }

        await _audit.WriteAsync(
            branchId,
            "inventory.damaged_recorded",
            "Product",
            request.ProductId.ToString(),
            new { request.Action, request.QtyDelta, request.Reason, request.ProductVariantId },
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
