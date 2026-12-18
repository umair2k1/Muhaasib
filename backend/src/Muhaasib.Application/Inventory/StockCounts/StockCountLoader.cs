using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.StockCounts;

internal static class StockCountLoader
{
    public static async Task<StockCountSessionDto> BuildSessionDtoAsync(
        IAppDbContext db,
        Guid tenantId,
        StockCountSession session,
        CancellationToken ct)
    {
        var productIds = session.Lines.Select(l => l.ProductId).Distinct().ToList();
        var variantIds = session.Lines
            .Where(l => l.ProductVariantId.HasValue)
            .Select(l => l.ProductVariantId!.Value)
            .Distinct()
            .ToList();

        var productNames = productIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Set<Product>()
                .AsNoTracking()
                .Where(p => p.TenantId == tenantId && productIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.Name, ct);

        var variantNames = variantIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Set<ProductVariant>()
                .AsNoTracking()
                .Where(v => v.TenantId == tenantId && variantIds.Contains(v.Id))
                .ToDictionaryAsync(v => v.Id, v => v.Name, ct);

        var lineDtos = session.Lines
            .Select(l => new StockCountLineDto(
                l.Id,
                l.ProductId,
                l.ProductVariantId,
                productNames.GetValueOrDefault(l.ProductId, string.Empty),
                l.ProductVariantId.HasValue ? variantNames.GetValueOrDefault(l.ProductVariantId.Value) : null,
                l.SystemQty,
                l.CountedQty,
                l.VarianceQty,
                l.UnitCost,
                l.VarianceValue,
                l.Notes))
            .OrderBy(l => l.ProductName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(l => l.VariantName ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new StockCountSessionDto(
            session.Id,
            session.BranchId,
            session.CountNumber,
            session.Status,
            session.Notes,
            session.CreatedAt,
            session.CreatedBy,
            session.ReconciledAt,
            session.ReconciledBy,
            session.CancelledAt,
            session.CancelledBy,
            session.CancelReason,
            StockCountProjection.ComputeSummary(session.Lines),
            lineDtos);
    }
}
