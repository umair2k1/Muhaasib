using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.Queries;

public class GetInventoryHandler : IRequestHandler<GetInventoryQuery, PagedResult<InventoryLineDto>>
{
    private readonly IReportingDbContext _db;

    public GetInventoryHandler(IReportingDbContext db)
    {
        _db = db;
    }

    public async Task<PagedResult<InventoryLineDto>> Handle(GetInventoryQuery request, CancellationToken ct)
    {
        var query = from bi in _db.Set<BranchInventory>().AsNoTracking()
                    join p in _db.Set<Product>().AsNoTracking() on bi.ProductId equals p.Id
                    join pv in _db.Set<ProductVariant>().AsNoTracking() on bi.ProductVariantId equals pv.Id into pvGroup
                    from pv in pvGroup.DefaultIfEmpty()
                    select new
                    {
                        bi.ProductId,
                        bi.ProductVariantId,
                        bi.BranchId,
                        ProductName = p.Name,
                        p.Category,
                        bi.StockQty,
                        bi.InTransitQty,
                        bi.DamagedQty,
                        bi.CostPrice,
                        bi.SellPriceOverride,
                        ProductSellPrice = p.SellPrice,
                        ProductMrp = p.Mrp,
                        ProductExchangePrice = p.ExchangePrice,
                        p.GstRate,
                        p.HsnCode,
                        bi.LowStockThreshold,
                        ProductUnit = p.UnitOfMeasure,
                        ProductAllowDecimal = p.AllowDecimalQty,
                        ProductIsSerialized = p.IsSerialized,
                        ProductSecondaryUnit = p.SecondaryUnitOfMeasure,
                        ProductSecondaryFactor = p.SecondaryToBaseFactor,
                        VariantUnit = pv != null ? pv.UnitOfMeasure : null,
                        VariantAllowDecimal = pv != null ? pv.AllowDecimalQty : null,
                        VariantSecondaryUnit = pv != null ? pv.SecondaryUnitOfMeasure : null,
                        VariantSecondaryFactor = pv != null ? pv.SecondaryToBaseFactor : null,
                        VariantMrp = pv != null ? pv.Mrp : null,
                        VariantExchangePrice = pv != null ? pv.ExchangePrice : null
                    };

        if (request.BranchIds != null && request.BranchIds.Length > 0)
        {
            query = query.Where(x => request.BranchIds.Contains(x.BranchId));
        }

        if (!string.IsNullOrWhiteSpace(request.Category))
        {
            query = query.Where(x => x.Category == request.Category);
        }

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = $"%{request.Search.Trim()}%";
            query = query.Where(x => EF.Functions.Like(x.ProductName.ToLower(), search.ToLower()));
        }

        if (!string.IsNullOrWhiteSpace(request.StockStatus))
        {
            if (string.Equals(request.StockStatus, "OutOfStock", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(x => x.StockQty <= 0);
            }
            else if (string.Equals(request.StockStatus, "LowStock", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(x => x.StockQty > 0 && x.StockQty <= x.LowStockThreshold);
            }
            else if (string.Equals(request.StockStatus, "InStock", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(x => x.StockQty > x.LowStockThreshold);
            }
        }

        var totalCount = await query.CountAsync(ct);

        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 50 : request.PageSize;

        var rawItems = await query
            .OrderBy(x => x.ProductName)
            .ThenBy(x => x.BranchId)
            .ThenBy(x => x.ProductId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var items = rawItems.Select(x =>
        {
            var effectiveSellPrice = x.SellPriceOverride ?? x.ProductSellPrice;
            string status;
            if (x.StockQty <= 0)
            {
                status = "OutOfStock";
            }
            else if (x.StockQty <= x.LowStockThreshold)
            {
                status = "LowStock";
            }
            else
            {
                status = "InStock";
            }

            var uom = UomResolutionHelper.ResolveEffectiveUomFromValues(
                x.ProductUnit, x.ProductAllowDecimal, x.ProductIsSerialized,
                x.ProductSecondaryUnit, x.ProductSecondaryFactor,
                x.VariantUnit, x.VariantAllowDecimal,
                x.VariantSecondaryUnit, x.VariantSecondaryFactor);

            return new InventoryLineDto(
                x.ProductId,
                x.BranchId,
                x.ProductName,
                x.Category,
                x.StockQty,
                x.CostPrice,
                effectiveSellPrice,
                x.GstRate,
                x.HsnCode,
                status,
                x.InTransitQty,
                x.DamagedQty,
                x.ProductVariantId,
                x.LowStockThreshold,
                uom.BaseUnit,
                uom.AllowDecimalQty,
                uom.SecondaryUnit,
                uom.SecondaryToBaseFactor,
                x.VariantMrp ?? x.ProductMrp,
                x.VariantExchangePrice ?? x.ProductExchangePrice);
        }).ToList();

        return new PagedResult<InventoryLineDto>(items, totalCount, page, pageSize);
    }
}
