using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Catalog.Products.CreateProduct;

public class CreateProductHandler : IRequestHandler<CreateProductCommand, Guid>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly TimeProvider _clock;

    public CreateProductHandler(IAppDbContext db, IAccessScope scope, TimeProvider clock)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
    }

    public async Task<Guid> Handle(CreateProductCommand request, CancellationToken ct)
    {
        var category = await CatalogAttributeHelper.ResolveCategoryAsync(
            _db, _scope.TenantId, request.CategoryId, request.Category, ct);

        var effectiveCategoryName = category?.Name ?? request.Category;
        var now = _clock.GetUtcNow();

        Dictionary<string, string> productAttrs;
        if (request.Variants is { Count: > 0 })
        {
            productAttrs = CatalogAttributeHelper.ValidateAttributes(null, request.AttributeValues);
        }
        else
        {
            productAttrs = CatalogAttributeHelper.ValidateAttributes(category, request.AttributeValues);
        }

        var product = Product.Create(
            _scope.TenantId,
            request.Name,
            effectiveCategoryName,
            request.SellPrice,
            request.PurchasePrice,
            request.GstRate,
            request.HsnCode,
            now,
            category?.Id,
            productAttrs,
            request.WholesalePrice,
            request.MinimumSellingPrice,
            request.IsSerialized,
            request.WarrantyMonths,
            request.RequiresSerialForWarranty,
            request.UnitOfMeasure,
            request.AllowDecimalQty,
            request.SecondaryUnitOfMeasure,
            request.SecondaryToBaseFactor,
            request.Mrp,
            request.ExchangePrice);

        if (request.Description != null)
        {
            product.UpdateDescription(request.Description);
        }

        if (request.IsTaxable.HasValue)
        {
            product.SetTaxable(request.IsTaxable.Value);
        }

        await _db.Set<Product>().AddAsync(product, ct);

        var variantsToCreate = new List<ProductVariant>();
        if (request.Variants is { Count: > 0 })
        {
            var seenSkus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var hasDefault = request.Variants.Any(v => v.IsDefault);

            for (var i = 0; i < request.Variants.Count; i++)
            {
                var v = request.Variants[i];
                var trimmedSku = v.Sku.Trim();
                if (!seenSkus.Add(trimmedSku))
                {
                    throw new DomainException("variant_sku_taken", $"Duplicate SKU '{trimmedSku}' in request.");
                }

                await CatalogAttributeHelper.EnsureSkuUniqueAsync(_db, _scope.TenantId, trimmedSku, null, ct);
                var validatedVariantAttrs = CatalogAttributeHelper.ValidateAttributes(
                    category, v.AttributeValues, productAttrs);

                var variant = ProductVariant.Create(
                    _scope.TenantId,
                    product.Id,
                    trimmedSku,
                    v.Name,
                    v.SellPrice,
                    v.PurchasePrice,
                    validatedVariantAttrs,
                    isDefault: v.IsDefault || (!hasDefault && i == 0),
                    createdAt: now,
                    wholesalePrice: v.WholesalePrice,
                    minimumSellingPrice: v.MinimumSellingPrice,
                    mrp: v.Mrp ?? request.Mrp,
                    exchangePrice: v.ExchangePrice ?? request.ExchangePrice);

                if (v.UnitOfMeasure is not null || v.AllowDecimalQty.HasValue
                    || v.SecondaryUnitOfMeasure is not null || v.SecondaryToBaseFactor.HasValue)
                {
                    variant.ConfigureUnitOfMeasureOverride(
                        v.UnitOfMeasure,
                        v.AllowDecimalQty,
                        v.SecondaryUnitOfMeasure,
                        v.SecondaryToBaseFactor,
                        product);
                }

                variantsToCreate.Add(variant);
            }
        }
        else
        {
            var defaultSku = $"SKU-{product.Id.ToString("N")[..8].ToUpperInvariant()}";
            variantsToCreate.Add(ProductVariant.Create(
                _scope.TenantId,
                product.Id,
                defaultSku,
                "Default",
                product.SellPrice,
                product.PurchasePrice,
                productAttrs,
                isDefault: true,
                createdAt: now,
                wholesalePrice: product.WholesalePrice,
                minimumSellingPrice: product.MinimumSellingPrice,
                mrp: product.Mrp,
                exchangePrice: product.ExchangePrice));
        }

        await _db.Set<ProductVariant>().AddRangeAsync(variantsToCreate, ct);
        await _db.SaveChangesAsync(ct);
        return product.Id;
    }
}
