using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Sales.Search;

public class GetPosProductHandler : IRequestHandler<GetPosProductQuery, PosProductDetailDto>
{
    private readonly IAppDbContext _db;
    private readonly IBranchContext _branchContext;

    public GetPosProductHandler(IAppDbContext db, IBranchContext branchContext)
    {
        _db = db;
        _branchContext = branchContext;
    }

    public async Task<PosProductDetailDto> Handle(GetPosProductQuery request, CancellationToken ct)
    {
        var product = await _db.Set<Product>().AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == request.Id && p.IsActive, ct);

        if (product == null)
        {
            throw new DomainException("product_not_found", $"Product '{request.Id}' was not found.");
        }

        var currentBranchId = _branchContext.CurrentBranchId;

        var invQuery = _db.Set<BranchInventory>().AsNoTracking()
            .Where(bi => bi.ProductId == product.Id);

        if (currentBranchId.HasValue)
        {
            invQuery = invQuery.Where(bi => bi.BranchId == currentBranchId.Value);
        }

        var inventoryRows = await invQuery.ToListAsync(ct);
        var stockQty = inventoryRows.Sum(x => x.StockQty);
        var threshold = inventoryRows.Count > 0 ? inventoryRows.Max(x => x.LowStockThreshold) : 3;

        string stockStatus;
        if (stockQty <= 0)
        {
            stockStatus = "OutOfStock";
        }
        else if (stockQty <= threshold)
        {
            stockStatus = "LowStock";
        }
        else
        {
            stockStatus = "InStock";
        }

        // Available IMEIs currently InStock at current branch
        var imeiQuery = _db.Set<InventoryImei>().AsNoTracking()
            .Where(i => i.ProductId == product.Id && i.Status == ImeiStatus.InStock);

        if (currentBranchId.HasValue)
        {
            imeiQuery = imeiQuery.Where(i => i.BranchId == currentBranchId.Value);
        }

        var availableImeis = await imeiQuery
            .OrderBy(i => i.Imei)
            .Select(i => i.Imei)
            .ToListAsync(ct);

        var defaultVariant = await _db.Set<ProductVariant>().AsNoTracking()
            .Where(v => v.ProductId == product.Id && v.IsActive)
            .OrderByDescending(v => v.IsDefault)
            .FirstOrDefaultAsync(ct);

        var baseSellPrice = defaultVariant?.SellPrice ?? product.SellPrice;
        var branchInv = currentBranchId.HasValue ? inventoryRows.FirstOrDefault(x => x.BranchId == currentBranchId.Value) : null;
        var sellPrice = branchInv?.ResolveSellPrice(baseSellPrice) ?? baseSellPrice;
        var wholesalePrice = defaultVariant?.WholesalePrice ?? product.WholesalePrice;
        var minimumSellingPrice = defaultVariant?.MinimumSellingPrice ?? product.MinimumSellingPrice;

        var uom = product.ResolveEffectiveUom(defaultVariant);

        return new PosProductDetailDto(
            product.Id,
            product.Name,
            product.Category,
            sellPrice,
            product.GstRate,
            product.HsnCode,
            stockQty,
            stockStatus,
            availableImeis.AsReadOnly(),
            wholesalePrice,
            minimumSellingPrice,
            uom.BaseUnit,
            uom.AllowDecimalQty,
            uom.SecondaryUnit,
            uom.SecondaryToBaseFactor,
            product.IsSerialized,
            defaultVariant?.Mrp ?? product.Mrp,
            defaultVariant?.ExchangePrice ?? product.ExchangePrice);
    }
}
