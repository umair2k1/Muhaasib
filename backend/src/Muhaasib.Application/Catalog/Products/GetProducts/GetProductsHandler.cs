using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;

namespace Muhaasib.Application.Catalog.Products.GetProducts;

public class GetProductsHandler : IRequestHandler<GetProductsQuery, PagedResult<ProductDto>>
{
    private readonly IAppDbContext _db;

    public GetProductsHandler(IAppDbContext db)
    {
        _db = db;
    }

    public async Task<PagedResult<ProductDto>> Handle(GetProductsQuery request, CancellationToken ct)
    {
        var query = _db.Set<Product>().AsNoTracking();

        if (!string.IsNullOrWhiteSpace(request.Category))
        {
            query = query.Where(p => p.Category == request.Category);
        }

        if (request.CategoryId.HasValue)
        {
            query = query.Where(p => p.CategoryId == request.CategoryId.Value);
        }

        if (request.IsActive.HasValue)
        {
            query = query.Where(p => p.IsActive == request.IsActive.Value);
        }

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = $"%{request.Search.Trim().ToLowerInvariant()}%";
            query = query.Where(p =>
                EF.Functions.Like(p.Name.ToLower(), search)
                || p.Variants.Any(v => v.IsActive && (EF.Functions.Like(v.Sku.ToLower(), search) || EF.Functions.Like(v.Name.ToLower(), search))));
        }

        if (!string.IsNullOrWhiteSpace(request.AttributeKey))
        {
            query = _db.FilterProductsByAttribute(query, request.AttributeKey, request.AttributeValue);
        }

        var totalCount = await query.CountAsync(ct);

        var page = request.Page < 1 ? 1 : request.Page;
        var pageSize = request.PageSize < 1 ? 50 : request.PageSize;

        var items = await query
            .OrderBy(p => p.Name)
            .ThenBy(p => p.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(p => new ProductDto(
                p.Id,
                p.Name,
                p.Category,
                p.SellPrice,
                p.PurchasePrice,
                p.GstRate,
                p.IsTaxable,
                p.HsnCode,
                p.Description,
                p.IsActive,
                p.CategoryId,
                p.AttributeValues,
                p.Variants
                    .OrderByDescending(v => v.IsDefault)
                    .ThenBy(v => v.Name)
                    .Select(v => new ProductVariantDto(
                        v.Id,
                        v.ProductId,
                        v.Sku,
                        v.Name,
                        v.SellPrice,
                        v.PurchasePrice,
                        v.AttributeValues,
                        v.IsDefault,
                        v.IsActive,
                        v.WholesalePrice,
                        v.MinimumSellingPrice,
                        v.SavingsSpecialPrice,
                        v.UnitOfMeasure,
                        v.AllowDecimalQty,
                        v.SecondaryUnitOfMeasure,
                        v.SecondaryToBaseFactor,
                        v.Mrp,
                        v.ExchangePrice))
                    .ToList(),
                p.WholesalePrice,
                p.MinimumSellingPrice,
                p.IsSerialized,
                p.WarrantyMonths,
                p.RequiresSerialForWarranty,
                p.SavingsSpecialPrice,
                p.UnitOfMeasure,
                p.AllowDecimalQty,
                p.SecondaryUnitOfMeasure,
                p.SecondaryToBaseFactor,
                p.Mrp,
                p.ExchangePrice))
            .ToListAsync(ct);

        return new PagedResult<ProductDto>(items, totalCount, page, pageSize);
    }
}
