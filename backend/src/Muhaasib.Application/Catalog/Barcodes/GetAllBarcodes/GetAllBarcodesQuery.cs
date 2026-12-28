using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Application.Catalog.Barcodes.GetAllBarcodes;

public record GetAllBarcodesQuery() : IRequest<IReadOnlyList<ProductBarcodeDto>>, IReadOnlyRequest;

public class GetAllBarcodesHandler : IRequestHandler<GetAllBarcodesQuery, IReadOnlyList<ProductBarcodeDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;

    public GetAllBarcodesHandler(IAppDbContext db, IAccessScope scope, IBranchContext branchContext)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
    }

    public async Task<IReadOnlyList<ProductBarcodeDto>> Handle(GetAllBarcodesQuery request, CancellationToken ct)
    {
        var rows = await (
            from b in _db.Set<ProductBarcode>().AsNoTracking()
            join v in _db.Set<ProductVariant>().AsNoTracking() on b.ProductVariantId equals v.Id
            join p in _db.Set<Product>().AsNoTracking() on b.ProductId equals p.Id
            where b.TenantId == _scope.TenantId && v.IsActive && p.IsActive
            orderby b.IsPrimary descending, b.Barcode
            select new
            {
                b.Id,
                b.ProductId,
                b.ProductVariantId,
                b.Barcode,
                b.BarcodeType,
                b.Format,
                b.IsPrimary,
                b.CreatedAt,
                Product = p,
                Variant = v
            }).ToListAsync(ct);

        var branchId = _branchContext.CurrentBranchId;
        Dictionary<(Guid ProductId, Guid? VariantId), BranchInventory> invLookup = new();
        if (branchId.HasValue && rows.Count > 0)
        {
            var productIds = rows.Select(r => r.ProductId).Distinct().ToList();
            var invRows = await _db.Set<BranchInventory>()
                .AsNoTracking()
                .Where(bi => bi.TenantId == _scope.TenantId
                             && bi.BranchId == branchId.Value
                             && productIds.Contains(bi.ProductId))
                .ToListAsync(ct);
            invLookup = invRows.ToDictionary(bi => (bi.ProductId, bi.ProductVariantId));
        }

        return rows.Select(r =>
        {
            BranchInventory? inv = null;
            if (branchId.HasValue)
            {
                invLookup.TryGetValue((r.ProductId, r.ProductVariantId), out inv);
                inv ??= invLookup.GetValueOrDefault((r.ProductId, null));
            }

            var effectivePrice = inv?.ResolveSellPrice(r.Variant.SellPrice) ?? r.Variant.SellPrice;
            var uom = r.Product.ResolveEffectiveUom(r.Variant);
            return new ProductBarcodeDto(
                r.Id,
                r.ProductId,
                r.ProductVariantId,
                r.Barcode,
                r.BarcodeType,
                r.Format,
                r.IsPrimary,
                r.CreatedAt,
                r.Product.Name,
                r.Variant.Name,
                r.Variant.Sku,
                r.Product.Category,
                effectivePrice,
                r.Product.GstRate,
                r.Product.HsnCode,
                r.Variant.Mrp ?? r.Product.Mrp,
                r.Variant.ExchangePrice ?? r.Product.ExchangePrice,
                uom.BaseUnit,
                uom.AllowDecimalQty,
                uom.SecondaryUnit,
                uom.SecondaryToBaseFactor);
        }).ToList();
    }
}
