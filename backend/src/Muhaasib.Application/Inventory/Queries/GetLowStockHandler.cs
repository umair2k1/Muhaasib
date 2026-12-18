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
                        p.GstRate,
                        p.HsnCode,
                        bi.LowStockThreshold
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
                x.LowStockThreshold);
        }).ToList();

        return items;
    }
}
