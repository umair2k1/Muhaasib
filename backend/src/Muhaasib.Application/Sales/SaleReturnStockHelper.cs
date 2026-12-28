using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Inventory;
using Muhaasib.Application.Tenancy.LocationTypes;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales;

internal static class SaleReturnStockHelper
{
    public static async Task<Guid> ResolveAndValidateReturnBranchAsync(
        IAppDbContext db,
        Sale sale,
        Guid? requestedReturnBranchId,
        bool hasStockLines,
        CancellationToken ct)
    {
        var stockReturnBranchId = requestedReturnBranchId ?? sale.BranchId;

        if (requestedReturnBranchId.HasValue && requestedReturnBranchId.Value != sale.BranchId)
        {
            var originCaps = await LocationTypeResolver.LoadAuthoritativeCapabilitiesAsync(
                db, sale.TenantId, sale.BranchId, ct);
            if (originCaps.Branch.IsActive && originCaps.HoldsInventory)
            {
                throw new DomainValidationException(
                    "return_branch_redirect_not_allowed",
                    "Stock returns must return to the original sale location while it remains active and holds inventory.");
            }
        }

        if (requestedReturnBranchId.HasValue || hasStockLines)
        {
            await LocationTypeResolver.EnsureInventoryReturnLocationAsync(
                db, sale.TenantId, stockReturnBranchId, ct);
        }

        return stockReturnBranchId;
    }

    public static async Task RestoreItemStockAsync(
        IAppDbContext db,
        IInventoryStockService stockService,
        Sale sale,
        SaleItem item,
        Guid stockReturnBranchId,
        string movementType,
        string refType,
        ISet<Guid> initializedProductIds,
        CancellationToken ct,
        bool isDamaged = false)
    {
        decimal? imeiPurchasePrice = null;
        var soldImeis = await db.Set<InventoryImei>()
            .Where(i => i.TenantId == sale.TenantId
                && i.SaleId == sale.Id
                && i.SaleItemId == item.Id
                && i.Status == ImeiStatus.Sold)
            .ToListAsync(ct);
        foreach (var imeiRow in soldImeis)
        {
            imeiPurchasePrice ??= imeiRow.PurchasePrice;
            if (isDamaged)
            {
                imeiRow.RestoreToDamaged(stockReturnBranchId);
            }
            else
            {
                imeiRow.RestoreToStock(stockReturnBranchId);
            }
        }

        var productId = item.ProductId!.Value;
        var restoreQty = item.Qty;
        if (string.Equals(movementType, MovementType.SaleVoid, StringComparison.Ordinal))
        {
            var shortageQty = await db.Set<PendingStockDiscrepancy>().AsNoTracking()
                .Where(d => d.TenantId == sale.TenantId && d.SaleItemId == item.Id)
                .Select(d => (decimal?)d.ShortageQty)
                .FirstOrDefaultAsync(ct);

            if (shortageQty.HasValue)
            {
                restoreQty = Math.Max(0m, item.Qty - shortageQty.Value);
            }
        }

        if (restoreQty == 0m)
        {
            return;
        }

        var restoreVariantId = item.ProductVariantId;
        if (restoreVariantId.HasValue)
        {
            var hasVariantRow = await db.Set<BranchInventory>().AsNoTracking()
                .AnyAsync(bi => bi.TenantId == sale.TenantId
                             && bi.BranchId == stockReturnBranchId
                             && bi.ProductId == productId
                             && bi.ProductVariantId == restoreVariantId, ct);
            if (!hasVariantRow)
            {
                var hasProductLevelRow = await db.Set<BranchInventory>().AsNoTracking()
                    .AnyAsync(bi => bi.TenantId == sale.TenantId
                                 && bi.BranchId == stockReturnBranchId
                                 && bi.ProductId == productId
                                 && bi.ProductVariantId == null, ct);
                if (hasProductLevelRow)
                    restoreVariantId = null;
            }
        }

        decimal? seedCostPrice = null;
        var shouldCheckSeedCost = restoreVariantId.HasValue
            || initializedProductIds.Add(productId);
        if (shouldCheckSeedCost)
        {
            var existingDestCost = await db.Set<BranchInventory>().AsNoTracking()
                .Where(bi => bi.TenantId == sale.TenantId
                          && bi.BranchId == stockReturnBranchId
                          && bi.ProductId == productId
                          && bi.ProductVariantId == restoreVariantId)
                .Select(bi => (decimal?)bi.CostPrice)
                .FirstOrDefaultAsync(ct);

            if (!existingDestCost.HasValue || existingDestCost.Value <= 0m)
            {
                seedCostPrice = await ResolveReturnedUnitCostAsync(db, sale, item, imeiPurchasePrice, ct);
            }
        }

        if (isDamaged)
        {
            await stockService.IncreaseDamagedStockAsync(
                stockReturnBranchId,
                productId,
                restoreQty,
                seedCostPrice,
                refType,
                sale.Id.ToString(),
                ct,
                restoreVariantId,
                MovementType.SaleRefundDamaged);
            await stockService.AdjustCostPoolQuantityOnlyAsync(productId, restoreVariantId, restoreQty, ct);
        }
        else
        {
            await stockService.IncreaseStockAsync(
                stockReturnBranchId,
                productId,
                restoreQty,
                seedCostPrice,
                movementType,
                refType,
                sale.Id.ToString(),
                ct,
                restoreVariantId);
        }
    }

    private static async Task<decimal?> ResolveReturnedUnitCostAsync(
        IAppDbContext db,
        Sale sale,
        SaleItem item,
        decimal? imeiPurchasePrice,
        CancellationToken ct)
    {
        if (imeiPurchasePrice is > 0m)
            return imeiPurchasePrice.Value;

        if (item.PurchasePriceSnapshot is > 0m)
            return item.PurchasePriceSnapshot.Value;

        var productId = item.ProductId!.Value;
        var saleMovementCost = await db.Set<InventoryMovement>().AsNoTracking()
            .Where(m => m.TenantId == sale.TenantId
                     && m.BranchId == sale.BranchId
                     && m.ProductId == productId
                     && m.RefType == "Sale"
                     && m.RefId == sale.Id.ToString()
                     && m.UnitCost > 0m)
            .Select(m => (decimal?)m.UnitCost)
            .FirstOrDefaultAsync(ct);
        if (saleMovementCost is > 0m)
            return saleMovementCost.Value;

        var originCost = await db.Set<BranchInventory>().AsNoTracking()
            .Where(bi => bi.TenantId == sale.TenantId
                      && bi.BranchId == sale.BranchId
                      && bi.ProductId == productId
                      && bi.CostPrice > 0m)
            .Select(bi => (decimal?)bi.CostPrice)
            .FirstOrDefaultAsync(ct);
        if (originCost is > 0m)
            return originCost.Value;

        var catalogPurchasePrice = await db.Set<Product>().AsNoTracking()
            .Where(p => p.TenantId == sale.TenantId && p.Id == productId && p.PurchasePrice > 0m)
            .Select(p => (decimal?)p.PurchasePrice)
            .FirstOrDefaultAsync(ct);
        return catalogPurchasePrice;
    }
}
