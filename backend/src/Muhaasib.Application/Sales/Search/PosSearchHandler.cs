using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Sales.Search;

public class PosSearchHandler : IRequestHandler<PosSearchQuery, IReadOnlyList<PosSearchResultDto>>
{
    private readonly IAppDbContext _db;
    private readonly IBranchContext _branchContext;

    public PosSearchHandler(IAppDbContext db, IBranchContext branchContext)
    {
        _db = db;
        _branchContext = branchContext;
    }

    public async Task<IReadOnlyList<PosSearchResultDto>> Handle(PosSearchQuery request, CancellationToken ct)
    {
        var rawQuery = (request.Q ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(rawQuery))
        {
            return Array.Empty<PosSearchResultDto>();
        }

        var currentBranchId = _branchContext.CurrentBranchId;

        // 1. Check if rawQuery looks like an IMEI (14-16 digits)
        var isImeiCandidate = rawQuery.Length >= 14 && rawQuery.Length <= 16 && rawQuery.All(char.IsAsciiDigit);
        List<Guid> imeiProductIds = new();

        if (isImeiCandidate)
        {
            var imeiQuery = _db.Set<InventoryImei>().AsNoTracking()
                .Where(x => x.Imei == rawQuery && x.Status == ImeiStatus.InStock);

            if (currentBranchId.HasValue)
            {
                imeiQuery = imeiQuery.Where(x => x.BranchId == currentBranchId.Value);
            }

            imeiProductIds = await imeiQuery
                .Select(x => x.ProductId)
                .Distinct()
                .ToListAsync(ct);
        }

        // 2. Exact barcode or SKU match
        var normalizedBarcode = ProductBarcode.Normalize(rawQuery);
        var barcodeProductIds = await _db.Set<ProductBarcode>().AsNoTracking()
            .Where(b => b.NormalizedBarcode == normalizedBarcode)
            .Select(b => b.ProductId)
            .Distinct()
            .ToListAsync(ct);

        var lowerQuery = rawQuery.ToLowerInvariant();
        var skuProductIds = await _db.Set<ProductVariant>().AsNoTracking()
            .Where(v => v.IsActive && v.Sku.ToLower() == lowerQuery)
            .Select(v => v.ProductId)
            .Distinct()
            .ToListAsync(ct);

        // 3. Name search matching products case-insensitively
        var searchPattern = $"%{lowerQuery}%";
        var productsQuery = _db.Set<Product>().AsNoTracking()
            .Where(p => p.IsActive && (
                EF.Functions.Like(p.Name.ToLower(), searchPattern) ||
                imeiProductIds.Contains(p.Id) ||
                barcodeProductIds.Contains(p.Id) ||
                skuProductIds.Contains(p.Id)));
        var matchedProducts = await productsQuery.ToListAsync(ct);
        if (matchedProducts.Count == 0)
        {
            return Array.Empty<PosSearchResultDto>();
        }

        var matchedProductIds = matchedProducts.Select(p => p.Id).ToList();

        // 3. Load branch inventory for these products
        var inventoryQuery = _db.Set<BranchInventory>().AsNoTracking()
            .Where(bi => matchedProductIds.Contains(bi.ProductId));

        if (currentBranchId.HasValue)
        {
            inventoryQuery = inventoryQuery.Where(bi => bi.BranchId == currentBranchId.Value);
        }

        var inventoryRows = await inventoryQuery.ToListAsync(ct);

        var defaultVariants = await _db.Set<ProductVariant>().AsNoTracking()
            .Where(v => matchedProductIds.Contains(v.ProductId) && v.IsActive)
            .OrderByDescending(v => v.IsDefault)
            .ToListAsync(ct);
        var defaultVariantByProduct = defaultVariants
            .GroupBy(v => v.ProductId)
            .ToDictionary(g => g.Key, g => g.First());

        // Group inventory by ProductId
        var inventoryByProduct = inventoryRows
            .GroupBy(bi => bi.ProductId)
            .ToDictionary(
                g => g.Key,
                g => new
                {
                    StockQty = g.Sum(x => x.StockQty),
                    LowStockThreshold = g.Max(x => x.LowStockThreshold)
                });

        var results = new List<PosSearchResultDto>();

        foreach (var product in matchedProducts)
        {
            int stockQty;
            string stockStatus;

            if (inventoryByProduct.TryGetValue(product.Id, out var inv))
            {
                stockQty = inv.StockQty;
                if (stockQty <= 0)
                {
                    stockStatus = "OutOfStock";
                }
                else if (stockQty <= inv.LowStockThreshold)
                {
                    stockStatus = "LowStock";
                }
                else
                {
                    stockStatus = "InStock";
                }
            }
            else
            {
                stockQty = 0;
                stockStatus = "OutOfStock";
            }

            defaultVariantByProduct.TryGetValue(product.Id, out var defaultVariant);
            results.Add(new PosSearchResultDto(
                product.Id,
                product.Name,
                product.Category,
                defaultVariant?.SellPrice ?? product.SellPrice,
                product.GstRate,
                product.HsnCode,
                stockQty,
                stockStatus,
                defaultVariant?.WholesalePrice ?? product.WholesalePrice,
                defaultVariant?.MinimumSellingPrice ?? product.MinimumSellingPrice));
        }

        // Order results so exact barcode / IMEI / SKU matches appear first, followed by name ordering
        var exactIds = imeiProductIds.Concat(barcodeProductIds).Concat(skuProductIds).ToHashSet();
        if (exactIds.Count > 0)
        {
            results = results
                .OrderByDescending(r => exactIds.Contains(r.ProductId))
                .ThenBy(r => r.Name)
                .ToList();
        }
        else
        {
            results = results.OrderBy(r => r.Name).ToList();
        }

        return results;
    }
}
