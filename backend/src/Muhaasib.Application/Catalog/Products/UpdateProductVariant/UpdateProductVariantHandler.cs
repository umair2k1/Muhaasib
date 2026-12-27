using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Identity;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Catalog.Products.UpdateProductVariant;

public class UpdateProductVariantHandler : IRequestHandler<UpdateProductVariantCommand>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public UpdateProductVariantHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task Handle(UpdateProductVariantCommand request, CancellationToken ct)
    {
        var variant = await _db.Set<ProductVariant>()
            .FirstOrDefaultAsync(v => v.Id == request.VariantId && v.ProductId == request.ProductId && v.TenantId == _scope.TenantId, ct);

        if (variant == null)
        {
            throw new DomainException("variant_not_found", $"Variant '{request.VariantId}' was not found.");
        }

        if (request.Sku != null)
        {
            await CatalogAttributeHelper.EnsureSkuUniqueAsync(_db, _scope.TenantId, request.Sku, variant.Id, ct);
            variant.SetSku(request.Sku);
        }

        if (request.Name != null)
        {
            variant.Rename(request.Name);
        }

        if (request.SellPrice.HasValue || request.PurchasePrice.HasValue
            || request.WholesalePrice.HasValue || request.MinimumSellingPrice.HasValue
            || request.ClearWholesalePrice || request.ClearMinimumSellingPrice
            || request.Mrp.HasValue || request.ExchangePrice.HasValue
            || request.ClearMrp || request.ClearExchangePrice)
        {
            var isPriceChange = request.SellPrice.HasValue
                || request.WholesalePrice.HasValue
                || request.MinimumSellingPrice.HasValue
                || request.ClearWholesalePrice
                || request.ClearMinimumSellingPrice
                || request.Mrp.HasValue
                || request.ExchangePrice.HasValue
                || request.ClearMrp
                || request.ClearExchangePrice;

            if (isPriceChange && !await UserAccessLoader.IsLiveOwnerAsync(_db, _scope.TenantId, _scope.UserId, ct))
            {
                throw new DomainException(
                    "forbidden",
                    "Only owners can directly modify variant catalogue prices. Submit a price suggestion for owner approval.");
            }

            var newWholesale = request.ClearWholesalePrice
                ? (decimal?)null
                : (request.WholesalePrice ?? variant.WholesalePrice);
            var newMsp = request.ClearMinimumSellingPrice
                ? (decimal?)null
                : (request.MinimumSellingPrice ?? variant.MinimumSellingPrice);
            var newMrp = request.ClearMrp ? (decimal?)null : (request.Mrp ?? variant.Mrp);
            var newExchange = request.ClearExchangePrice ? (decimal?)null : (request.ExchangePrice ?? variant.ExchangePrice);

            variant.UpdatePricingTiers(
                request.SellPrice ?? variant.SellPrice,
                newWholesale,
                newMsp,
                request.PurchasePrice ?? variant.PurchasePrice);
            variant.SetMrpAndExchangePrice(newMrp, newExchange);
        }

        if (request.AttributeValues != null)
        {
            var product = await _db.Set<Product>()
                .AsNoTracking()
                .FirstAsync(p => p.Id == request.ProductId, ct);
            var category = await CatalogAttributeHelper.ResolveCategoryAsync(
                _db, _scope.TenantId, product.CategoryId, product.Category, ct);
            var validated = CatalogAttributeHelper.ValidateAttributes(
                category, request.AttributeValues, product.AttributeValues);
            variant.SetAttributeValues(validated);
        }

        if (request.IsDefault.HasValue)
        {
            if (request.IsDefault.Value)
            {
                var others = await _db.Set<ProductVariant>()
                    .Where(v => v.ProductId == request.ProductId && v.Id != variant.Id && v.IsDefault)
                    .ToListAsync(ct);
                foreach (var other in others)
                {
                    other.SetDefault(false);
                }
            }
            variant.SetDefault(request.IsDefault.Value);
        }

        if (request.IsActive.HasValue)
        {
            if (request.IsActive.Value) variant.Activate();
            else variant.Deactivate();
        }

        if (request.ClearUnitOfMeasureOverrides || request.ClearSecondaryUnit
            || request.UnitOfMeasure is not null || request.AllowDecimalQty.HasValue
            || request.SecondaryUnitOfMeasure is not null || request.SecondaryToBaseFactor.HasValue)
        {
            var parentProduct = await _db.Set<Product>()
                .AsNoTracking()
                .FirstAsync(p => p.Id == request.ProductId, ct);

            if (request.ClearUnitOfMeasureOverrides)
            {
                variant.ConfigureUnitOfMeasureOverride(null, null, null, null, parentProduct);
            }
            else
            {
                variant.ConfigureUnitOfMeasureOverride(
                    request.UnitOfMeasure ?? variant.UnitOfMeasure,
                    request.AllowDecimalQty ?? variant.AllowDecimalQty,
                    request.ClearSecondaryUnit ? null : (request.SecondaryUnitOfMeasure ?? variant.SecondaryUnitOfMeasure),
                    request.ClearSecondaryUnit ? null : (request.SecondaryToBaseFactor ?? variant.SecondaryToBaseFactor),
                    parentProduct);
            }
        }

        await _db.SaveChangesAsync(ct);
    }
}
