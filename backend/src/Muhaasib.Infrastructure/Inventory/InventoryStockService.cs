using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Inventory;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Infrastructure.Observability;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.Infrastructure.Inventory;

public class InventoryStockService : IInventoryStockService
{
    private readonly MuhaasibDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public InventoryStockService(
        MuhaasibDbContext db,
        IAccessScope scope,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task ReserveAndDecrementStockAsync(Guid branchId, Guid productId, int qty,
        string movementType, string refType, string refId, CancellationToken ct, Guid? productVariantId = null,
        bool allowProductLevelFallback = false)
    {
        if (qty <= 0) throw new DomainValidationException("invalid_quantity", "Quantity must be positive.");

        var costPrice = await _db.Set<BranchInventory>()
            .Where(bi => bi.TenantId == _scope.TenantId && bi.BranchId == branchId && bi.ProductId == productId
                && (bi.ProductVariantId == productVariantId || (allowProductLevelFallback && bi.ProductVariantId == null)))
            .OrderByDescending(bi => bi.ProductVariantId == productVariantId)
            .Select(bi => bi.CostPrice)
            .FirstOrDefaultAsync(ct);

        int affected;
        if (productVariantId.HasValue)
        {
            var variantId = productVariantId.Value;
            var hasVariantRow = !allowProductLevelFallback || await _db.Set<BranchInventory>()
                .AnyAsync(bi => bi.TenantId == _scope.TenantId && bi.BranchId == branchId && bi.ProductId == productId
                    && bi.ProductVariantId == variantId, ct);

            if (hasVariantRow)
            {
                affected = await _db.Database.ExecuteSqlInterpolatedAsync($@"
                    UPDATE branch_inventory
                    SET stock_qty = stock_qty - {qty}
                    WHERE tenant_id = {_scope.TenantId} AND branch_id = {branchId} AND product_id = {productId}
                      AND product_variant_id = {variantId} AND stock_qty >= {qty}", ct);
            }
            else
            {
                affected = await _db.Database.ExecuteSqlInterpolatedAsync($@"
                    UPDATE branch_inventory
                    SET stock_qty = stock_qty - {qty}
                    WHERE tenant_id = {_scope.TenantId} AND branch_id = {branchId} AND product_id = {productId}
                      AND product_variant_id IS NULL AND stock_qty >= {qty}", ct);
            }
        }
        else
        {
            affected = await _db.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE branch_inventory
                SET stock_qty = stock_qty - {qty}
                WHERE tenant_id = {_scope.TenantId} AND branch_id = {branchId} AND product_id = {productId}
                  AND product_variant_id IS NULL AND stock_qty >= {qty}", ct);
        }

        if (affected == 0)
            throw new DomainValidationException("insufficient_stock",
                "Not enough stock available at this branch for the requested quantity.");

        Guid? effectiveVariantId = productVariantId;
        if (productVariantId.HasValue && allowProductLevelFallback)
        {
            var hasVariantRow = await _db.Set<BranchInventory>()
                .AnyAsync(bi => bi.TenantId == _scope.TenantId && bi.BranchId == branchId && bi.ProductId == productId
                    && bi.ProductVariantId == productVariantId.Value, ct);
            if (!hasVariantRow)
            {
                effectiveVariantId = null;
            }
        }

        var pooledCost = await FindPoolAverageCostAsync(productId, effectiveVariantId, ct);
        var movementUnitCost = pooledCost ?? costPrice;

        if (!string.Equals(movementType, MovementType.TransferOut, StringComparison.Ordinal))
        {
            await AdjustCostPoolQtyAsync(productId, effectiveVariantId, -qty, ct);
        }

        var movement = InventoryMovement.Create(
            _scope.TenantId,
            branchId,
            productId,
            null,
            movementType,
            -qty,
            movementUnitCost,
            refType,
            refId,
            _scope.IsAuthenticated ? _scope.UserId : null,
            deviceId: RequestAttribution.ResolveDeviceId(_scope, _clientContext),
            operationId: RequestAttribution.ResolveOperationId(_operationContext, _clientContext),
            productVariantId: productVariantId);
        await _db.Set<InventoryMovement>().AddAsync(movement, ct);
        if (_operationContext is OperationContext opCtx)
        {
            opCtx.RecordedMovements.Add(movement);
        }
    }

    public async Task<StockDeductionResult> DeductStockOrClampAsync(Guid branchId, Guid productId, int qty,
        string movementType, string refType, string refId, CancellationToken ct, Guid? productVariantId = null,
        bool allowProductLevelFallback = false)
    {
        if (qty <= 0) throw new DomainValidationException("invalid_quantity", "Quantity must be positive.");

        var candidate = await LockInventoryRowForDeductionAsync(branchId, productId, productVariantId, allowProductLevelFallback, ct);

        Guid? effectiveVariantId = candidate is null ? productVariantId : candidate.ProductVariantId;
        var availableBefore = candidate?.StockQty ?? 0;
        var costPrice = candidate?.CostPrice ?? 0m;
        var deductedQty = Math.Min(qty, Math.Max(0, availableBefore));
        var shortageQty = qty - deductedQty;

        var pooledCost = await FindPoolAverageCostAsync(productId, effectiveVariantId, ct);
        if (!pooledCost.HasValue && candidate is null && productVariantId.HasValue)
        {
            pooledCost = await FindPoolAverageCostAsync(productId, null, ct);
        }
        var movementUnitCost = pooledCost ?? costPrice;

        if (candidate is not null && deductedQty > 0)
        {
            await _db.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE branch_inventory
                SET stock_qty = stock_qty - {deductedQty}
                WHERE id = {candidate.Id}
                  AND tenant_id = {_scope.TenantId}
                  AND stock_qty >= {deductedQty}", ct);

            // Keep any tracked entity in sync with the atomic SQL update within this DbContext scope.
            var tracked = _db.ChangeTracker.Entries<BranchInventory>()
                .FirstOrDefault(e => e.Entity.Id == candidate.Id && e.State != EntityState.Deleted);
            if (tracked is not null)
            {
                await tracked.ReloadAsync(ct);
            }

            if (!string.Equals(movementType, MovementType.TransferOut, StringComparison.Ordinal))
            {
                await AdjustCostPoolQtyAsync(productId, effectiveVariantId, -deductedQty, ct);
            }

            var movement = InventoryMovement.Create(
                _scope.TenantId,
                branchId,
                productId,
                null,
                movementType,
                -deductedQty,
                movementUnitCost,
                refType,
                refId,
                _scope.IsAuthenticated ? _scope.UserId : null,
                deviceId: RequestAttribution.ResolveDeviceId(_scope, _clientContext),
                operationId: RequestAttribution.ResolveOperationId(_operationContext, _clientContext),
                productVariantId: productVariantId);
            await _db.Set<InventoryMovement>().AddAsync(movement, ct);
            if (_operationContext is OperationContext opCtx)
            {
                opCtx.RecordedMovements.Add(movement);
            }
        }

        return new StockDeductionResult(
            DeductedQty: deductedQty,
            AvailableQtyBefore: Math.Max(0, availableBefore),
            ShortageQty: shortageQty,
            UnitCost: Money.Round2(movementUnitCost));
    }

    private sealed record LockedInventoryRow(Guid Id, Guid? ProductVariantId, int StockQty, decimal CostPrice);

    private async Task<LockedInventoryRow?> LockInventoryRowForDeductionAsync(
        Guid branchId, Guid productId, Guid? productVariantId, bool allowProductLevelFallback, CancellationToken ct)
    {
        if (productVariantId.HasValue)
        {
            var variantId = productVariantId.Value;
            var variantRow = await _db.Database
                .SqlQuery<LockedInventoryRow>($@"
                    SELECT id AS ""Id"",
                           product_variant_id AS ""ProductVariantId"",
                           stock_qty AS ""StockQty"",
                           cost_price AS ""CostPrice""
                    FROM branch_inventory
                    WHERE tenant_id = {_scope.TenantId}
                      AND branch_id = {branchId}
                      AND product_id = {productId}
                      AND product_variant_id = {variantId}
                    FOR UPDATE")
                .FirstOrDefaultAsync(ct);

            if (variantRow is not null || !allowProductLevelFallback)
                return variantRow;
        }

        return await _db.Database
            .SqlQuery<LockedInventoryRow>($@"
                SELECT id AS ""Id"",
                       product_variant_id AS ""ProductVariantId"",
                       stock_qty AS ""StockQty"",
                       cost_price AS ""CostPrice""
                FROM branch_inventory
                WHERE tenant_id = {_scope.TenantId}
                  AND branch_id = {branchId}
                  AND product_id = {productId}
                  AND product_variant_id IS NULL
                FOR UPDATE")
            .FirstOrDefaultAsync(ct);
    }

    public async Task IncreaseStockAsync(Guid branchId, Guid productId, int qty, decimal? newCostPrice,
        string movementType, string refType, string refId, CancellationToken ct, Guid? productVariantId = null,
        bool applyCostOnlyIfNewRow = false)
    {
        if (qty <= 0) throw new DomainValidationException("invalid_quantity", "Quantity must be positive.");

        var row = await FindOrCreateBranchInventoryAsync(branchId, productId, productVariantId, ct);
        var isNewRow = _db.Entry(row).State == EntityState.Added;
        var effectiveCost = applyCostOnlyIfNewRow && !isNewRow ? null : newCostPrice;
        row.IncreaseStock(qty, effectiveCost);

        if (!string.Equals(movementType, MovementType.Purchase, StringComparison.Ordinal)
            && !string.Equals(movementType, MovementType.TransferIn, StringComparison.Ordinal))
        {
            await AdjustCostPoolQtyAsync(productId, productVariantId, qty, ct);
        }

        await RecordMovementAsync(branchId, productId, movementType, qty, row.CostPrice, refType, refId, productVariantId, ct);
    }

    public async Task DispatchTransferStockAsync(Guid branchId, Guid productId, int qty,
        string refType, string refId, CancellationToken ct, Guid? productVariantId = null)
    {
        if (qty <= 0) throw new DomainValidationException("invalid_quantity", "Quantity must be positive.");

        var costPrice = await _db.Set<BranchInventory>()
            .Where(bi => bi.TenantId == _scope.TenantId && bi.BranchId == branchId && bi.ProductId == productId
                && bi.ProductVariantId == productVariantId)
            .Select(bi => bi.CostPrice)
            .FirstOrDefaultAsync(ct);

        int affected;
        if (productVariantId.HasValue)
        {
            var variantId = productVariantId.Value;
            affected = await _db.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE branch_inventory
                SET stock_qty = stock_qty - {qty},
                    in_transit_qty = in_transit_qty + {qty}
                WHERE tenant_id = {_scope.TenantId} AND branch_id = {branchId} AND product_id = {productId}
                  AND product_variant_id = {variantId} AND stock_qty >= {qty}", ct);
        }
        else
        {
            affected = await _db.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE branch_inventory
                SET stock_qty = stock_qty - {qty},
                    in_transit_qty = in_transit_qty + {qty}
                WHERE tenant_id = {_scope.TenantId} AND branch_id = {branchId} AND product_id = {productId}
                  AND product_variant_id IS NULL AND stock_qty >= {qty}", ct);
        }

        if (affected == 0)
            throw new DomainValidationException("insufficient_stock",
                "Not enough stock available at this branch for the requested quantity.");

        var pooledCost = await FindPoolAverageCostAsync(productId, productVariantId, ct);
        var movementUnitCost = pooledCost ?? costPrice;
        await RecordMovementAsync(branchId, productId, MovementType.TransferOut, -qty, movementUnitCost, refType, refId, productVariantId, ct);
    }

    public async Task ReleaseInTransitStockAsync(Guid branchId, Guid productId, int qty,
        CancellationToken ct, Guid? productVariantId = null)
    {
        if (qty <= 0) throw new DomainValidationException("invalid_quantity", "Quantity must be positive.");

        var released = await _db.Database
            .SqlQuery<bool>($@"SELECT public.release_branch_in_transit_stock({_scope.TenantId}, {branchId}, {productId}, {productVariantId}, {qty}) AS ""Value""")
            .SingleAsync(ct);

        if (!released)
            throw new DomainValidationException("insufficient_in_transit_stock",
                "Not enough in-transit stock at source branch for the requested receipt or closure.");
    }

    public async Task IncreaseDamagedStockAsync(Guid branchId, Guid productId, int qty, decimal? unitCost,
        string refType, string refId, CancellationToken ct, Guid? productVariantId = null,
        string movementType = MovementType.TransferDamaged)
    {
        if (qty <= 0) throw new DomainValidationException("invalid_quantity", "Quantity must be positive.");

        var row = await FindOrCreateBranchInventoryAsync(branchId, productId, productVariantId, ct);
        row.IncreaseDamagedStock(qty, unitCost);

        var movementCost = unitCost is > 0m ? unitCost.Value : row.CostPrice;
        await RecordMovementAsync(branchId, productId, movementType, qty, movementCost, refType, refId, productVariantId, ct);
    }

    public async Task MoveStockToDamagedAsync(Guid branchId, Guid productId, int qty,
        string refType, string refId, CancellationToken ct, Guid? productVariantId = null,
        IReadOnlyList<string>? serialNumbers = null)
    {
        if (qty <= 0) throw new DomainValidationException("invalid_quantity", "Quantity must be positive.");

        if (serialNumbers is { Count: > 0 })
        {
            var normalized = serialNumbers
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (normalized.Count != qty)
                throw new DomainValidationException("imei_count_mismatch",
                    $"Expected {qty} unique serial/IMEI number(s), but received {normalized.Count}.");

            var imeiRows = await _db.Set<InventoryImei>()
                .FromSqlInterpolated($@"
                    SELECT * FROM inventory_imeis
                    WHERE tenant_id = {_scope.TenantId}
                      AND branch_id = {branchId}
                      AND product_id = {productId}
                      AND status = {ImeiStatus.InStock}
                    FOR UPDATE")
                .ToListAsync(ct);

            var lookup = imeiRows.ToDictionary(i => i.Imei, StringComparer.OrdinalIgnoreCase);
            foreach (var serial in normalized)
            {
                if (!lookup.TryGetValue(serial, out var row))
                    throw new DomainValidationException("imei_not_available",
                        $"Serial/IMEI '{serial}' is not available in stock at this branch.");
                row.MarkDamagedFromStock(branchId);
            }
        }

        var costPrice = await _db.Set<BranchInventory>()
            .Where(bi => bi.TenantId == _scope.TenantId && bi.BranchId == branchId && bi.ProductId == productId
                && bi.ProductVariantId == productVariantId)
            .Select(bi => bi.CostPrice)
            .FirstOrDefaultAsync(ct);

        int affected;
        if (productVariantId.HasValue)
        {
            var variantId = productVariantId.Value;
            affected = await _db.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE branch_inventory
                SET stock_qty = stock_qty - {qty},
                    damaged_qty = damaged_qty + {qty}
                WHERE tenant_id = {_scope.TenantId} AND branch_id = {branchId} AND product_id = {productId}
                  AND product_variant_id = {variantId} AND stock_qty >= {qty}", ct);
        }
        else
        {
            affected = await _db.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE branch_inventory
                SET stock_qty = stock_qty - {qty},
                    damaged_qty = damaged_qty + {qty}
                WHERE tenant_id = {_scope.TenantId} AND branch_id = {branchId} AND product_id = {productId}
                  AND product_variant_id IS NULL AND stock_qty >= {qty}", ct);
        }

        if (affected == 0)
            throw new DomainValidationException("insufficient_stock",
                "Not enough sellable stock available at this branch to mark as damaged.");

        var pooledCost = await FindPoolAverageCostAsync(productId, productVariantId, ct);
        var movementCost = pooledCost ?? costPrice;
        await RecordMovementAsync(branchId, productId, MovementType.DamagedAdjustment, -qty, movementCost, refType, refId, productVariantId, ct);
    }

    public async Task AdjustDamagedStockAsync(Guid branchId, Guid productId, int qtyDelta,
        string refType, string refId, CancellationToken ct, Guid? productVariantId = null)
    {
        if (qtyDelta == 0) throw new DomainValidationException("invalid_quantity", "Quantity delta cannot be zero.");

        if (qtyDelta > 0)
        {
            await IncreaseDamagedStockAsync(branchId, productId, qtyDelta, null, refType, refId, ct, productVariantId, MovementType.DamagedAdjustment);
            await AdjustCostPoolQtyAsync(productId, productVariantId, qtyDelta, ct);
            return;
        }

        var qty = -qtyDelta;
        var costPrice = await _db.Set<BranchInventory>()
            .Where(bi => bi.TenantId == _scope.TenantId && bi.BranchId == branchId && bi.ProductId == productId
                && bi.ProductVariantId == productVariantId)
            .Select(bi => bi.CostPrice)
            .FirstOrDefaultAsync(ct);

        int affected;
        if (productVariantId.HasValue)
        {
            var variantId = productVariantId.Value;
            affected = await _db.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE branch_inventory
                SET damaged_qty = damaged_qty - {qty}
                WHERE tenant_id = {_scope.TenantId} AND branch_id = {branchId} AND product_id = {productId}
                  AND product_variant_id = {variantId} AND damaged_qty >= {qty}", ct);
        }
        else
        {
            affected = await _db.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE branch_inventory
                SET damaged_qty = damaged_qty - {qty}
                WHERE tenant_id = {_scope.TenantId} AND branch_id = {branchId} AND product_id = {productId}
                  AND product_variant_id IS NULL AND damaged_qty >= {qty}", ct);
        }

        if (affected == 0)
            throw new DomainValidationException("insufficient_damaged_stock",
                "Not enough damaged stock available at this branch for the requested write-off.");

        await AdjustCostPoolQtyAsync(productId, productVariantId, -qty, ct);

        var pooledCost = await FindPoolAverageCostAsync(productId, productVariantId, ct);
        var movementCost = pooledCost ?? costPrice;
        await RecordMovementAsync(branchId, productId, MovementType.DamagedAdjustment, -qty, movementCost, refType, refId, productVariantId, ct);
    }

    public Task AdjustCostPoolQuantityOnlyAsync(Guid productId, Guid? productVariantId, int qtyDelta, CancellationToken ct) =>
        AdjustCostPoolQtyAsync(productId, productVariantId, qtyDelta, ct);

    private async Task<BranchInventory> FindOrCreateBranchInventoryAsync(
        Guid branchId, Guid productId, Guid? productVariantId, CancellationToken ct)
    {
        var existing = _db.ChangeTracker.Entries<BranchInventory>()
            .Where(e => e.State != EntityState.Deleted)
            .Select(e => e.Entity)
            .FirstOrDefault(bi => bi.TenantId == _scope.TenantId && bi.BranchId == branchId
                && bi.ProductId == productId && bi.ProductVariantId == productVariantId)
            ?? await _db.Set<BranchInventory>()
                .FirstOrDefaultAsync(bi => bi.TenantId == _scope.TenantId && bi.BranchId == branchId
                    && bi.ProductId == productId && bi.ProductVariantId == productVariantId, ct);

        if (existing is not null)
            return existing;

        var row = BranchInventory.Create(_scope.TenantId, branchId, productId, productVariantId);
        await _db.Set<BranchInventory>().AddAsync(row, ct);
        return row;
    }

    private async Task RecordMovementAsync(
        Guid branchId, Guid productId, string movementType, int qtyDelta, decimal unitCost,
        string refType, string refId, Guid? productVariantId, CancellationToken ct)
    {
        var movement = InventoryMovement.Create(
            _scope.TenantId,
            branchId,
            productId,
            null,
            movementType,
            qtyDelta,
            unitCost,
            refType,
            refId,
            _scope.IsAuthenticated ? _scope.UserId : null,
            deviceId: RequestAttribution.ResolveDeviceId(_scope, _clientContext),
            operationId: RequestAttribution.ResolveOperationId(_operationContext, _clientContext),
            productVariantId: productVariantId);
        await _db.Set<InventoryMovement>().AddAsync(movement, ct);
        if (_operationContext is OperationContext opCtx)
        {
            opCtx.RecordedMovements.Add(movement);
        }
    }

    public async Task<InventoryImeiSnapshot> LoadImeiForSaleAsync(Guid branchId, string imei, CancellationToken ct)
    {
        var row = await _db.Set<InventoryImei>()
            .AsNoTracking()
            .Where(i => i.TenantId == _scope.TenantId && i.BranchId == branchId && i.Imei == imei)
            .OrderByDescending(i => i.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (row is null)
            throw new DomainValidationException("imei_not_found", $"IMEI {imei} was not found at this branch.");
        if (row.Status != ImeiStatus.InStock)
            throw new DomainValidationException("imei_not_available", $"IMEI {imei} is not available (status: {row.Status}).");
        return new InventoryImeiSnapshot(row.Id, row.ProductId, row.BranchId, row.PurchasePrice, row.Status);
    }

    public async Task SellImeiAsync(Guid imeiRowId, Guid saleId, Guid saleItemId, CancellationToken ct)
    {
        var preTracked = _db.ChangeTracker.Entries<InventoryImei>()
            .FirstOrDefault(e => e.Entity.Id == imeiRowId && e.State != EntityState.Deleted);
        var row = await _db.Set<InventoryImei>().FromSqlInterpolated($@"
            SELECT * FROM inventory_imeis WHERE id = {imeiRowId} AND tenant_id = {_scope.TenantId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);
        if (row is null) throw new DomainValidationException("imei_not_found", "IMEI record not found.");
        if (preTracked is not null)
        {
            // Refresh from the locked row so EF Core identity resolution never serves a stale pre-lock Status.
            await _db.Entry(row).ReloadAsync(ct);
        }
        row.MarkSold(saleId, saleItemId);
    }

    public async Task RestoreImeiToStockAsync(Guid imeiRowId, CancellationToken ct)
    {
        var preTracked = _db.ChangeTracker.Entries<InventoryImei>()
            .FirstOrDefault(e => e.Entity.Id == imeiRowId && e.State != EntityState.Deleted);
        var row = await _db.Set<InventoryImei>().FromSqlInterpolated($@"
            SELECT * FROM inventory_imeis WHERE id = {imeiRowId} AND tenant_id = {_scope.TenantId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);
        if (row is null) throw new DomainValidationException("imei_not_found", "IMEI record not found.");
        if (preTracked is not null)
        {
            await _db.Entry(row).ReloadAsync(ct);
        }
        row.RestoreToStock();
    }

    public async Task<PooledWacRecalculation> RecordPurchaseStockAsync(
        Guid branchId,
        Guid productId,
        Guid? productVariantId,
        Guid purchaseId,
        int qty,
        decimal basePurchaseRate,
        LandedCostAllocation allocation,
        DateTimeOffset now,
        Guid userId,
        string? deviceId,
        string? operationId,
        CancellationToken ct)
    {
        var pool = _db.ChangeTracker.Entries<InventoryCostPool>()
            .Where(e => e.State != EntityState.Deleted)
            .Select(e => e.Entity)
            .FirstOrDefault(p => p.TenantId == _scope.TenantId && p.ProductId == productId && p.ProductVariantId == productVariantId)
            ?? await _db.Set<InventoryCostPool>()
                .FirstOrDefaultAsync(p => p.TenantId == _scope.TenantId && p.ProductId == productId && p.ProductVariantId == productVariantId, ct);

        if (pool is null)
        {
            var existingBranchRows = await _db.Set<BranchInventory>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(bi => bi.TenantId == _scope.TenantId && bi.ProductId == productId && bi.ProductVariantId == productVariantId)
                .Select(bi => new { bi.StockQty, bi.DamagedQty, bi.CostPrice })
                .ToListAsync(ct);

            var inTransitRows = await _db.Set<InventoryTransfer>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(t => t.TenantId == _scope.TenantId
                    && t.ProductId == productId
                    && t.ProductVariantId == productVariantId
                    && (t.Status == TransferStatus.Pending || t.Status == TransferStatus.PartiallyReceived))
                .Select(t => new { Remaining = t.Qty - t.ReceivedQty - t.DamagedQty - t.ShortQty, t.UnitCost })
                .ToListAsync(ct);

            var inTransitQty = inTransitRows.Sum(t => t.Remaining);
            var inTransitValue = inTransitRows.Sum(t => t.Remaining * t.UnitCost);

            var existingQty = existingBranchRows.Sum(r => r.StockQty + r.DamagedQty) + inTransitQty;
            var existingValue = existingBranchRows.Sum(r => (r.StockQty + r.DamagedQty) * r.CostPrice) + inTransitValue;
            var existingAvg = existingQty > 0 ? Money.Round2(existingValue / existingQty) : 0m;

            pool = InventoryCostPool.Create(_scope.TenantId, productId, productVariantId, existingAvg, existingQty, now);
            await _db.Set<InventoryCostPool>().AddAsync(pool, ct);
        }

        var recalculation = pool.ApplyPurchase(qty, allocation.TotalLandedCost, now);

        var history = InventoryCostHistory.Create(
            _scope.TenantId,
            branchId,
            productId,
            productVariantId,
            purchaseId,
            recalculation,
            basePurchaseRate,
            allocation,
            userId,
            now,
            deviceId,
            operationId);
        await _db.Set<InventoryCostHistory>().AddAsync(history, ct);

        await IncreaseStockAsync(
            branchId,
            productId,
            qty,
            recalculation.NewAvgCost,
            MovementType.Purchase,
            "Purchase",
            purchaseId.ToString(),
            ct,
            productVariantId);

        return recalculation;
    }

    public async Task<decimal> GetPooledAverageCostAsync(Guid productId, Guid? productVariantId, CancellationToken ct, Guid? branchId = null)
    {
        var pooledCost = await FindPoolAverageCostAsync(productId, productVariantId, ct);
        if (pooledCost.HasValue)
            return pooledCost.Value;

        if (productVariantId.HasValue)
        {
            var productLevelPool = await FindPoolAverageCostAsync(productId, null, ct);
            if (productLevelPool.HasValue)
                return productLevelPool.Value;
        }

        var branchCostQuery = _db.Set<BranchInventory>()
            .AsNoTracking()
            .Where(bi => bi.TenantId == _scope.TenantId && bi.ProductId == productId && bi.CostPrice > 0m);

        if (branchId.HasValue)
        {
            var branchSpecific = await branchCostQuery
                .Where(bi => bi.BranchId == branchId.Value && (bi.ProductVariantId == productVariantId || bi.ProductVariantId == null))
                .OrderByDescending(bi => bi.ProductVariantId == productVariantId)
                .Select(bi => (decimal?)bi.CostPrice)
                .FirstOrDefaultAsync(ct);
            if (branchSpecific.HasValue)
                return branchSpecific.Value;
        }

        var anyBranchCost = await branchCostQuery
            .Where(bi => bi.ProductVariantId == productVariantId || bi.ProductVariantId == null)
            .OrderByDescending(bi => bi.ProductVariantId == productVariantId)
            .Select(bi => (decimal?)bi.CostPrice)
            .FirstOrDefaultAsync(ct);
        if (anyBranchCost.HasValue)
            return anyBranchCost.Value;

        if (productVariantId.HasValue)
        {
            var variantCost = await _db.Set<ProductVariant>()
                .AsNoTracking()
                .Where(v => v.TenantId == _scope.TenantId && v.Id == productVariantId.Value && v.PurchasePrice > 0m)
                .Select(v => (decimal?)v.PurchasePrice)
                .FirstOrDefaultAsync(ct);
            if (variantCost.HasValue)
                return variantCost.Value;
        }

        var productCost = await _db.Set<Product>()
            .AsNoTracking()
            .Where(p => p.TenantId == _scope.TenantId && p.Id == productId && p.PurchasePrice > 0m)
            .Select(p => (decimal?)p.PurchasePrice)
            .FirstOrDefaultAsync(ct);

        return productCost ?? 0m;
    }

    private async Task<decimal?> FindPoolAverageCostAsync(Guid productId, Guid? productVariantId, CancellationToken ct)
    {
        var tracked = _db.ChangeTracker.Entries<InventoryCostPool>()
            .Where(e => e.State != EntityState.Deleted)
            .Select(e => e.Entity)
            .FirstOrDefault(p => p.TenantId == _scope.TenantId && p.ProductId == productId && p.ProductVariantId == productVariantId);

        if (tracked is not null)
            return tracked.AverageUnitCost;

        return await _db.Set<InventoryCostPool>()
            .AsNoTracking()
            .Where(p => p.TenantId == _scope.TenantId && p.ProductId == productId && p.ProductVariantId == productVariantId)
            .Select(p => (decimal?)p.AverageUnitCost)
            .FirstOrDefaultAsync(ct);
    }

    private async Task AdjustCostPoolQtyAsync(Guid productId, Guid? productVariantId, int qtyDelta, CancellationToken ct)
    {
        if (qtyDelta == 0) return;

        if (productVariantId.HasValue)
        {
            await _db.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE inventory_cost_pools
                SET total_qty = GREATEST(0, total_qty + {qtyDelta}),
                    updated_at = now()
                WHERE tenant_id = {_scope.TenantId}
                  AND product_id = {productId}
                  AND product_variant_id = {productVariantId.Value}", ct);
        }
        else
        {
            await _db.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE inventory_cost_pools
                SET total_qty = GREATEST(0, total_qty + {qtyDelta}),
                    updated_at = now()
                WHERE tenant_id = {_scope.TenantId}
                  AND product_id = {productId}
                  AND product_variant_id IS NULL", ct);
        }
    }
}
