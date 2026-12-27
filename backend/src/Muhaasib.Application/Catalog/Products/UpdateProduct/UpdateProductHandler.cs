using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Identity;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Catalog.Products.UpdateProduct;

public class UpdateProductHandler : IRequestHandler<UpdateProductCommand>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public UpdateProductHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task Handle(UpdateProductCommand request, CancellationToken ct)
    {
        var product = await _db.Set<Product>().FirstOrDefaultAsync(p => p.Id == request.Id, ct);
        if (product == null)
        {
            throw new DomainException("product_not_found", $"Product '{request.Id}' was not found.");
        }

        if (request.Name != null)
        {
            product.Rename(request.Name);
        }

        ProductCategory? resolvedCategory = null;
        if (request.ClearCategory)
        {
            product.SetCategory(null, null);
        }
        else if (request.CategoryId.HasValue || request.Category != null)
        {
            if (!request.CategoryId.HasValue && string.IsNullOrWhiteSpace(request.Category))
            {
                product.SetCategory(null, null);
            }
            else
            {
                resolvedCategory = await CatalogAttributeHelper.ResolveCategoryAsync(
                    _db, _scope.TenantId, request.CategoryId, request.Category ?? product.Category, ct);
                var effectiveCategory = resolvedCategory?.Name ?? request.Category ?? product.Category;
                product.SetCategory(effectiveCategory, resolvedCategory?.Id ?? request.CategoryId);
            }
        }
        else if (product.CategoryId.HasValue)
        {
            resolvedCategory = await CatalogAttributeHelper.ResolveCategoryAsync(
                _db, _scope.TenantId, product.CategoryId, null, ct);
        }

        if (request.AttributeValues != null)
        {
            var validated = CatalogAttributeHelper.ValidateAttributes(resolvedCategory, request.AttributeValues);
            product.SetAttributeValues(validated);
        }
        else if (request.CategoryId.HasValue && resolvedCategory != null)
        {
            var hasVariants = await _db.Set<ProductVariant>().AnyAsync(v => v.ProductId == product.Id, ct);
            if (!hasVariants)
            {
                var revalidated = CatalogAttributeHelper.ValidateAttributes(
                    resolvedCategory,
                    product.AttributeValues.ToDictionary(kv => kv.Key, kv => (string?)kv.Value));
                product.SetAttributeValues(revalidated);
            }
        }

        if (request.HsnCode != null)
        {
            product.SetHsnCode(string.IsNullOrWhiteSpace(request.HsnCode) ? null : request.HsnCode.Trim());
        }

        if (request.IsTaxable.HasValue)
        {
            product.SetTaxable(request.IsTaxable.Value);
        }

        if (request.SellPrice.HasValue || request.PurchasePrice.HasValue || request.GstRate.HasValue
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
                    "Only owners can directly modify catalogue prices. Submit a price suggestion for owner approval.");
            }

            var newWholesale = request.ClearWholesalePrice
                ? (decimal?)null
                : (request.WholesalePrice ?? product.WholesalePrice);
            var newMsp = request.ClearMinimumSellingPrice
                ? (decimal?)null
                : (request.MinimumSellingPrice ?? product.MinimumSellingPrice);
            var newMrp = request.ClearMrp ? (decimal?)null : (request.Mrp ?? product.Mrp);
            var newExchange = request.ClearExchangePrice ? (decimal?)null : (request.ExchangePrice ?? product.ExchangePrice);

            product.UpdatePricingTiers(
                request.SellPrice ?? product.SellPrice,
                newWholesale,
                newMsp,
                request.PurchasePrice ?? product.PurchasePrice,
                request.GstRate ?? product.GstRate);
            product.SetMrpAndExchangePrice(newMrp, newExchange);

            var defaultVariant = await _db.Set<ProductVariant>()
                .FirstOrDefaultAsync(v => v.ProductId == product.Id && v.TenantId == _scope.TenantId && v.IsDefault, ct);
            if (defaultVariant is not null)
            {
                var variantWholesale = request.ClearWholesalePrice
                    ? (decimal?)null
                    : (request.WholesalePrice ?? defaultVariant.WholesalePrice);
                var variantMsp = request.ClearMinimumSellingPrice
                    ? (decimal?)null
                    : (request.MinimumSellingPrice ?? defaultVariant.MinimumSellingPrice);
                var variantMrp = request.ClearMrp ? (decimal?)null : (request.Mrp ?? defaultVariant.Mrp);
                var variantExchange = request.ClearExchangePrice ? (decimal?)null : (request.ExchangePrice ?? defaultVariant.ExchangePrice);

                defaultVariant.UpdatePricingTiers(
                    request.SellPrice ?? defaultVariant.SellPrice,
                    variantWholesale,
                    variantMsp,
                    request.PurchasePrice ?? defaultVariant.PurchasePrice);
                defaultVariant.SetMrpAndExchangePrice(variantMrp, variantExchange);
            }
        }

        if (request.Description != null)
        {
            product.UpdateDescription(request.Description);
        }

        if (request.IsActive.HasValue)
        {
            if (request.IsActive.Value)
            {
                product.Activate();
            }
            else
            {
                product.Deactivate();
            }
        }

        if (request.IsSerialized.HasValue || request.WarrantyMonths.HasValue
            || request.ClearWarrantyMonths || request.RequiresSerialForWarranty.HasValue)
        {
            var nextIsSerialized = request.IsSerialized ?? product.IsSerialized;
            if (nextIsSerialized && await _db.Set<ProductVariant>().AnyAsync(
                v => v.TenantId == _scope.TenantId && v.ProductId == product.Id && v.AllowDecimalQty == true, ct))
            {
                throw new DomainValidationException(
                    "serialized_product_decimal_not_allowed",
                    "Cannot mark product as serialized while any variant allows decimal quantities.");
            }
            var effectiveWarrantyMonths = request.ClearWarrantyMonths
                ? (int?)null
                : (request.WarrantyMonths ?? product.WarrantyMonths);
            product.ConfigureSerializationAndWarranty(
                nextIsSerialized,
                effectiveWarrantyMonths,
                request.RequiresSerialForWarranty ?? product.RequiresSerialForWarranty);
        }

        if (request.UnitOfMeasure is not null || request.AllowDecimalQty.HasValue
            || request.SecondaryUnitOfMeasure is not null || request.SecondaryToBaseFactor.HasValue
            || request.ClearSecondaryUnit)
        {
            var nextBaseUnit = request.UnitOfMeasure ?? product.UnitOfMeasure;
            var nextAllowDecimal = request.AllowDecimalQty ?? product.AllowDecimalQty;
            var nextSecondaryUnit = request.ClearSecondaryUnit
                ? null
                : (request.SecondaryUnitOfMeasure ?? product.SecondaryUnitOfMeasure);
            var nextSecondaryFactor = request.ClearSecondaryUnit
                ? null
                : (request.SecondaryToBaseFactor ?? product.SecondaryToBaseFactor);
            product.ConfigureUnitOfMeasure(
                nextBaseUnit,
                nextAllowDecimal,
                nextSecondaryUnit,
                nextSecondaryFactor);
        }

        await _db.SaveChangesAsync(ct);
    }
}
