using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.Thresholds;

public class UpdateLowStockThresholdHandler : IRequestHandler<UpdateLowStockThresholdCommand, UpdateLowStockThresholdResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IAuditWriter _audit;

    public UpdateLowStockThresholdHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _audit = audit;
    }

    public async Task<UpdateLowStockThresholdResult> Handle(UpdateLowStockThresholdCommand request, CancellationToken ct)
    {
        var branchId = _branchContext.CurrentBranchId!.Value;
        var branchCaps = await LocationTypeResolver.LoadAuthoritativeCapabilitiesAsync(_db, _scope.TenantId, branchId, ct);
        if (!branchCaps.Branch.IsActive)
            throw new DomainValidationException("branch_inactive", $"Location '{branchCaps.Branch.Code}' is inactive.");
        if (!branchCaps.HoldsInventory)
            throw new DomainValidationException(
                "non_inventory_location_not_allowed",
                $"Location '{branchCaps.Branch.Name}' ({branchCaps.Branch.LocationType}) is not configured to hold inventory.");

        var productExists = await _db.Set<Product>()
            .AsNoTracking()
            .AnyAsync(p => p.TenantId == _scope.TenantId && p.Id == request.ProductId, ct);
        if (!productExists)
            throw new DomainValidationException("product_not_found", "Product not found.");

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

        var row = await _db.Set<BranchInventory>()
            .FirstOrDefaultAsync(bi => bi.TenantId == _scope.TenantId
                && bi.BranchId == branchId
                && bi.ProductId == request.ProductId
                && bi.ProductVariantId == request.ProductVariantId, ct);

        if (row is null)
        {
            row = BranchInventory.Create(_scope.TenantId, branchId, request.ProductId, request.ProductVariantId);
            await _db.Set<BranchInventory>().AddAsync(row, ct);
        }

        var previousThreshold = row.LowStockThreshold;
        row.SetLowStockThreshold(request.LowStockThreshold);

        await _audit.WriteAsync(
            branchId,
            "inventory.low_stock_threshold_updated",
            "BranchInventory",
            row.Id.ToString(),
            new
            {
                request.ProductId,
                request.ProductVariantId,
                PreviousThreshold = previousThreshold,
                NewThreshold = request.LowStockThreshold
            },
            ct);

        await _db.SaveChangesAsync(ct);

        return new UpdateLowStockThresholdResult(branchId, request.ProductId, request.ProductVariantId, row.LowStockThreshold);
    }
}
