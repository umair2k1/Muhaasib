using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Catalog.Products.GetProductVariants;

public class GetProductVariantsHandler : IRequestHandler<GetProductVariantsQuery, IReadOnlyList<ProductVariantDto>>
{
    private readonly IAppDbContext _db;

    public GetProductVariantsHandler(IAppDbContext db) => _db = db;

    public async Task<IReadOnlyList<ProductVariantDto>> Handle(GetProductVariantsQuery request, CancellationToken ct)
    {
        var productExists = await _db.Set<Product>().AsNoTracking().AnyAsync(p => p.Id == request.ProductId, ct);
        if (!productExists)
        {
            throw new DomainException("product_not_found", $"Product '{request.ProductId}' was not found.");
        }

        var query = _db.Set<ProductVariant>()
            .AsNoTracking()
            .Where(v => v.ProductId == request.ProductId);

        if (request.IsActive.HasValue)
        {
            query = query.Where(v => v.IsActive == request.IsActive.Value);
        }

        return await query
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
            .ToListAsync(ct);
    }
}
