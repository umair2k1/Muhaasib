using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Catalog.Products.AddProductVariant;

public class AddProductVariantHandler : IRequestHandler<AddProductVariantCommand, Guid>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly TimeProvider _clock;

    public AddProductVariantHandler(IAppDbContext db, IAccessScope scope, TimeProvider clock)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
    }

    public async Task<Guid> Handle(AddProductVariantCommand request, CancellationToken ct)
    {
        var product = await _db.Set<Product>()
            .FirstOrDefaultAsync(p => p.Id == request.ProductId && p.TenantId == _scope.TenantId, ct);

        if (product == null)
        {
            throw new DomainException("product_not_found", $"Product '{request.ProductId}' was not found.");
        }

        await CatalogAttributeHelper.EnsureSkuUniqueAsync(_db, _scope.TenantId, request.Sku, null, ct);

        var category = await CatalogAttributeHelper.ResolveCategoryAsync(
            _db, _scope.TenantId, product.CategoryId, product.Category, ct);

        var validatedAttrs = CatalogAttributeHelper.ValidateAttributes(
            category, request.AttributeValues, product.AttributeValues);

        if (request.IsDefault)
        {
            var existingDefaults = await _db.Set<ProductVariant>()
                .Where(v => v.ProductId == product.Id && v.IsDefault)
                .ToListAsync(ct);
            foreach (var d in existingDefaults)
            {
                d.SetDefault(false);
            }
        }

        var variant = ProductVariant.Create(
            _scope.TenantId,
            product.Id,
            request.Sku,
            request.Name,
            request.SellPrice,
            request.PurchasePrice,
            validatedAttrs,
            request.IsDefault,
            _clock.GetUtcNow(),
            request.WholesalePrice,
            request.MinimumSellingPrice,
            mrp: request.Mrp ?? product.Mrp,
            exchangePrice: request.ExchangePrice ?? product.ExchangePrice);

        if (request.UnitOfMeasure is not null || request.AllowDecimalQty.HasValue
            || request.SecondaryUnitOfMeasure is not null || request.SecondaryToBaseFactor.HasValue)
        {
            variant.ConfigureUnitOfMeasureOverride(
                request.UnitOfMeasure,
                request.AllowDecimalQty,
                request.SecondaryUnitOfMeasure,
                request.SecondaryToBaseFactor,
                product);
        }

        await _db.Set<ProductVariant>().AddAsync(variant, ct);
        await _db.SaveChangesAsync(ct);
        return variant.Id;
    }
}
