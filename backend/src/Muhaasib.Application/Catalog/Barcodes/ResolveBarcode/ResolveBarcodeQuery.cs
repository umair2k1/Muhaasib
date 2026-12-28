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
                Product = p,
                Variant = v
            }).ToListAsync(ct);

        if (matches.Count == 0)
            return Array.Empty<PosBarcodeLookupDto>();

        var variantIds = matches.Select(m => m.Variant.Id).Distinct().ToList();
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
            var effectiveSellPrice = m.Variant.SellPrice;
            if (invByVariant.TryGetValue(m.Variant.Id, out var inv))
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

            var uom = m.Product.ResolveEffectiveUom(m.Variant);
            results.Add(new PosBarcodeLookupDto(
                m.Product.Id,
                m.Variant.Id,
                m.Product.Name,
                m.Variant.Name,
                m.Variant.Sku,
                m.Product.Category,
                effectiveSellPrice,
                m.Variant.WholesalePrice,
                m.Variant.MinimumSellingPrice,
                m.Product.GstRate,
                m.Product.HsnCode,
                stockQty,
                stockStatus,
                m.Barcode,
                m.BarcodeType,
                m.Format,
                m.Variant.Mrp ?? m.Product.Mrp,
                m.Variant.ExchangePrice ?? m.Product.ExchangePrice,
                uom.BaseUnit,
                uom.AllowDecimalQty,
                uom.SecondaryUnit,
                uom.SecondaryToBaseFactor));
        }

        return results;
    }
}
