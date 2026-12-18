using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Inventory.Queries;

public class GetValuationHandler : IRequestHandler<GetValuationQuery, ValuationDto>
{
    private readonly IReportingDbContext _db;

    public GetValuationHandler(IReportingDbContext db)
    {
        _db = db;
    }

    public async Task<ValuationDto> Handle(GetValuationQuery request, CancellationToken ct)
    {
        var query = from bi in _db.Set<BranchInventory>().AsNoTracking()
                    join p in _db.Set<Product>().AsNoTracking() on bi.ProductId equals p.Id
                    join pv in _db.Set<ProductVariant>().AsNoTracking() on bi.ProductVariantId equals pv.Id into pvGroup
                    from pv in pvGroup.DefaultIfEmpty()
                    select new
                    {
                        bi.BranchId,
                        bi.ProductId,
                        bi.ProductVariantId,
                        ProductName = p.Name,
                        VariantName = pv != null ? pv.Name : null,
                        Sku = pv != null ? pv.Sku : null,
                        p.Category,
                        bi.StockQty,
                        bi.CostPrice,
                        bi.SellPriceOverride,
                        VariantSellPrice = pv != null ? (decimal?)pv.SellPrice : null,
                        ProductSellPrice = p.SellPrice
                    };

        if (request.BranchIds != null && request.BranchIds.Length > 0)
        {
            query = query.Where(x => request.BranchIds.Contains(x.BranchId));
        }

        var rows = await query.ToListAsync(ct);

        var costPools = await _db.Set<InventoryCostPool>()
            .AsNoTracking()
            .Select(cp => new { cp.ProductId, cp.ProductVariantId, cp.AverageUnitCost })
            .ToListAsync(ct);

        var poolLookup = costPools.ToDictionary(
            cp => (cp.ProductId, cp.ProductVariantId),
            cp => cp.AverageUnitCost);

        var valuationLines = rows.Select(x =>
        {
            var unitCost = poolLookup.TryGetValue((x.ProductId, x.ProductVariantId), out var pooledCost)
                ? pooledCost
                : x.CostPrice;
            var sellPrice = x.SellPriceOverride ?? x.VariantSellPrice ?? x.ProductSellPrice;
            return new StockValuationLine(x.Category, x.StockQty, unitCost, sellPrice);
        });

        var result = ValuationCalculator.Calculate(valuationLines);

        var variants = rows
            .GroupBy(x => new
            {
                x.ProductId,
                x.ProductVariantId,
                x.ProductName,
                x.VariantName,
                x.Sku,
                x.Category
            })
            .Select(g =>
            {
                var totalQty = g.Sum(x => x.StockQty);
                var pooledAvgCost = poolLookup.TryGetValue((g.Key.ProductId, g.Key.ProductVariantId), out var poolCost)
                    ? poolCost
                    : (totalQty > 0
                        ? Money.Round2(g.Sum(x => x.StockQty * x.CostPrice) / totalQty)
                        : g.Select(x => x.CostPrice).FirstOrDefault());

                var costVal = Money.Round2(totalQty * pooledAvgCost);
                var retailVal = Money.Round2(g.Sum(x =>
                {
                    var sellPrice = x.SellPriceOverride ?? x.VariantSellPrice ?? x.ProductSellPrice;
                    return x.StockQty * sellPrice;
                }));
                var potentialGross = Money.Round2(retailVal - costVal);

                return new VariantValuationDto(
                    ProductId: g.Key.ProductId,
                    ProductVariantId: g.Key.ProductVariantId,
                    ProductName: g.Key.ProductName,
                    VariantName: g.Key.VariantName,
                    Sku: g.Key.Sku,
                    Category: g.Key.Category,
                    TotalQty: totalQty,
                    PooledAverageCost: pooledAvgCost,
                    CostValuation: costVal,
                    RetailValuation: retailVal,
                    PotentialGrossValue: potentialGross);
            })
            .OrderBy(v => v.ProductName)
            .ThenBy(v => v.VariantName)
            .ToList();

        return new ValuationDto(result.CostValuation, result.RetailValuation, result.PotentialGrossValue, variants);
    }
}
