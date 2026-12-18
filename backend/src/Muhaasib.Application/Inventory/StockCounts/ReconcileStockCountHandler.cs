using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.StockCounts;

public class ReconcileStockCountHandler : IRequestHandler<ReconcileStockCountCommand, StockCountSessionDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IInventoryStockService _stockService;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;

    public ReconcileStockCountHandler(
        IAppDbContext db,
        IAccessScope scope,
        IInventoryStockService stockService,
        IAuditWriter audit,
        IBusinessClock clock)
    {
        _db = db;
        _scope = scope;
        _stockService = stockService;
        _audit = audit;
        _clock = clock;
    }

    public async Task<StockCountSessionDto> Handle(ReconcileStockCountCommand request, CancellationToken ct)
    {
        var session = await _db.Set<StockCountSession>()
            .Include(s => s.Lines)
            .FirstOrDefaultAsync(s => s.TenantId == _scope.TenantId && s.Id == request.SessionId, ct)
            ?? throw new DomainValidationException("stock_count_not_found", "Stock count session not found.");

        var now = _clock.UtcNow;
        session.Reconcile(_scope.UserId, now);

        // Enforce observation boundary inside the SERIALIZABLE transaction:
        // reject reconciliation if live stock changed after the snapshot was recorded,
        // preventing concurrent sales/receipts from being double-counted.
        var productIds = session.Lines.Select(l => l.ProductId).Distinct().ToList();
        var liveRows = await _db.Set<BranchInventory>()
            .AsNoTracking()
            .Where(bi => bi.TenantId == _scope.TenantId
                && bi.BranchId == session.BranchId
                && productIds.Contains(bi.ProductId))
            .Select(bi => new { bi.ProductId, bi.ProductVariantId, bi.StockQty, bi.CostPrice })
            .ToListAsync(ct);
        var liveLookup = liveRows.ToDictionary(bi => (bi.ProductId, bi.ProductVariantId));

        foreach (var line in session.Lines)
        {
            var liveQty = liveLookup.TryGetValue((line.ProductId, line.ProductVariantId), out var row)
                ? row.StockQty
                : 0;
            if (liveQty != line.SystemQty)
            {
                throw new DomainValidationException(
                    "stock_count_stale",
                    $"Live stock changed for product '{line.ProductId}' since count snapshot (snapshot: {line.SystemQty}, live: {liveQty}). Recount before reconciling.");
            }
        }

        var refId = session.Id.ToString();
        var adjustedLines = 0;

        foreach (var line in session.Lines)
        {
            var variance = line.VarianceQty;
            if (variance == 0)
                continue;

            if (variance > 0)
            {
                decimal? seedCost = null;
                if (!liveLookup.TryGetValue((line.ProductId, line.ProductVariantId), out var existingRow)
                    || existingRow.CostPrice <= 0m)
                {
                    seedCost = line.UnitCost > 0m ? line.UnitCost : null;
                }

                await _stockService.IncreaseStockAsync(
                    session.BranchId,
                    line.ProductId,
                    variance,
                    seedCost,
                    MovementType.StockCountAdjustment,
                    "StockCount",
                    refId,
                    ct,
                    line.ProductVariantId);
            }
            else
            {
                await _stockService.ReserveAndDecrementStockAsync(
                    session.BranchId,
                    line.ProductId,
                    -variance,
                    MovementType.StockCountAdjustment,
                    "StockCount",
                    refId,
                    ct,
                    line.ProductVariantId);
            }

            adjustedLines++;
        }

        var summary = StockCountProjection.ComputeSummary(session.Lines);

        await _audit.WriteAsync(
            session.BranchId,
            "inventory.stock_count_reconciled",
            "StockCountSession",
            session.Id.ToString(),
            new
            {
                session.CountNumber,
                AdjustedLines = adjustedLines,
                summary.NetVarianceQty,
                summary.TotalVarianceValue
            },
            ct);

        await _db.SaveChangesAsync(ct);

        return await StockCountLoader.BuildSessionDtoAsync(_db, _scope.TenantId, session, ct);
    }
}
