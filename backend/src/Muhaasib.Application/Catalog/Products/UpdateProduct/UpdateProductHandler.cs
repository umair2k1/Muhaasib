using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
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
        if (request.CategoryId.HasValue || request.Category != null)
        {
            resolvedCategory = await CatalogAttributeHelper.ResolveCategoryAsync(
                _db, _scope.TenantId, request.CategoryId, request.Category ?? product.Category, ct);
            var effectiveCategory = resolvedCategory?.Name ?? request.Category ?? product.Category;
            product.SetCategory(effectiveCategory, resolvedCategory?.Id ?? request.CategoryId);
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
            || request.ClearWholesalePrice || request.ClearMinimumSellingPrice)
        {
            var newWholesale = request.ClearWholesalePrice
                ? (decimal?)null
                : (request.WholesalePrice ?? product.WholesalePrice);
            var newMsp = request.ClearMinimumSellingPrice
                ? (decimal?)null
                : (request.MinimumSellingPrice ?? product.MinimumSellingPrice);

            product.UpdatePricingTiers(
                request.SellPrice ?? product.SellPrice,
                newWholesale,
                newMsp,
                request.PurchasePrice ?? product.PurchasePrice,
                request.GstRate ?? product.GstRate);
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

        await _db.SaveChangesAsync(ct);
    }
}
