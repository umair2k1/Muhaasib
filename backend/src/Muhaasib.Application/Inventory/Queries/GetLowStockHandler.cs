using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.Queries;

public class GetLowStockHandler : IRequestHandler<GetLowStockQuery, IReadOnlyList<InventoryLineDto>>
{
    private readonly IReportingDbContext _db;

    public GetLowStockHandler(IReportingDbContext db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<InventoryLineDto>> Handle(GetLowStockQuery request, CancellationToken ct)
    {
        var query = from bi in _db.Set<BranchInventory>().AsNoTracking()
                    join p in _db.Set<Product>().AsNoTracking() on bi.ProductId equals p.Id
                    join pv in _db.Set<ProductVariant>().AsNoTracking() on bi.ProductVariantId equals pv.Id into pvGroup
                    from pv in pvGroup.DefaultIfEmpty()
                    where bi.StockQty <= bi.LowStockThreshold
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

        var rawItems = await query
            .OrderBy(x => x.ProductName)
            .ThenBy(x => x.BranchId)
            .ToListAsync(ct);

        var items = rawItems.Select(x =>
        {
            var effectiveSellPrice = x.SellPriceOverride ?? x.ProductSellPrice;
            var status = x.StockQty <= 0 ? "OutOfStock" : "LowStock";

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

        return items;
    }
}
