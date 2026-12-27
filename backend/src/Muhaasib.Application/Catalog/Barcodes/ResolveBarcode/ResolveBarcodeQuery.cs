using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Catalog.Barcodes.ResolveBarcode;

public record ResolveBarcodeQuery(string Code)
    : IRequest<IReadOnlyList<PosBarcodeLookupDto>>, IReadOnlyRequest;

public class ResolveBarcodeHandler : IRequestHandler<ResolveBarcodeQuery, IReadOnlyList<PosBarcodeLookupDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;

    public ResolveBarcodeHandler(IAppDbContext db, IAccessScope scope, IBranchContext branchContext)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
    }

    public async Task<IReadOnlyList<PosBarcodeLookupDto>> Handle(ResolveBarcodeQuery request, CancellationToken ct)
    {
        var normalized = ProductBarcode.Normalize(request.Code);
        if (string.IsNullOrWhiteSpace(normalized))
            return Array.Empty<PosBarcodeLookupDto>();

        var matches = await (
            from b in _db.Set<ProductBarcode>().AsNoTracking()
            join v in _db.Set<ProductVariant>().AsNoTracking() on b.ProductVariantId equals v.Id
            join p in _db.Set<Product>().AsNoTracking() on b.ProductId equals p.Id
            where b.TenantId == _scope.TenantId
                  && b.NormalizedBarcode == normalized
                  && v.IsActive
                  && p.IsActive
            orderby b.IsPrimary descending, v.IsDefault descending, v.Name
            select new
            {
                b.Barcode,
                b.BarcodeType,
                b.Format,
                ProductId = p.Id,
                ProductName = p.Name,
                p.Category,
                p.GstRate,
                p.HsnCode,
                VariantId = v.Id,
                VariantName = v.Name,
                v.Sku,
                v.SellPrice,
                v.WholesalePrice,
                v.MinimumSellingPrice,
                Mrp = v.Mrp ?? p.Mrp,
                ExchangePrice = v.ExchangePrice ?? p.ExchangePrice
            }).ToListAsync(ct);

        if (matches.Count == 0)
            return Array.Empty<PosBarcodeLookupDto>();

        var variantIds = matches.Select(m => m.VariantId).Distinct().ToList();
        var currentBranchId = _branchContext.CurrentBranchId;

        var invQuery = _db.Set<BranchInventory>()
            .AsNoTracking()
            .Where(bi => bi.TenantId == _scope.TenantId && bi.ProductVariantId.HasValue && variantIds.Contains(bi.ProductVariantId.Value));

        if (currentBranchId.HasValue)
            invQuery = invQuery.Where(bi => bi.BranchId == currentBranchId.Value);

        var invRows = await invQuery.ToListAsync(ct);
        var invByVariant = invRows
            .GroupBy(bi => bi.ProductVariantId!.Value)
            .ToDictionary(
                g => g.Key,
                g => new
                {
                    StockQty = g.Sum(x => x.StockQty),
                    LowStockThreshold = g.Max(x => x.LowStockThreshold),
                    SellPriceOverride = g.Select(x => x.SellPriceOverride).FirstOrDefault(p => p.HasValue)
                });

        var results = new List<PosBarcodeLookupDto>(matches.Count);
        foreach (var m in matches)
        {
            var stockQty = 0m;
            var stockStatus = "OutOfStock";
            var effectiveSellPrice = m.SellPrice;
            if (invByVariant.TryGetValue(m.VariantId, out var inv))
            {
                stockQty = inv.StockQty;
                if (inv.SellPriceOverride.HasValue)
                    effectiveSellPrice = inv.SellPriceOverride.Value;
                stockStatus = stockQty <= 0
                    ? "OutOfStock"
                    : stockQty <= inv.LowStockThreshold
                        ? "LowStock"
                        : "InStock";
            }

            results.Add(new PosBarcodeLookupDto(
                m.ProductId,
                m.VariantId,
                m.ProductName,
                m.VariantName,
                m.Sku,
                m.Category,
                effectiveSellPrice,
                m.WholesalePrice,
                m.MinimumSellingPrice,
                m.GstRate,
                m.HsnCode,
                stockQty,
                stockStatus,
                m.Barcode,
                m.BarcodeType,
                m.Format,
                m.Mrp,
                m.ExchangePrice));
        }

        return results;
    }
}
