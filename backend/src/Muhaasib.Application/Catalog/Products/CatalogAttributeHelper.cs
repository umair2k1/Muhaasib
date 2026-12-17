using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Catalog.Products;

internal static class CatalogAttributeHelper
{
    public static async Task<ProductCategory?> ResolveCategoryAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid? categoryId,
        string? categoryName,
        CancellationToken ct)
    {
        if (categoryId.HasValue)
        {
            var cat = await db.Set<ProductCategory>()
                .Include(c => c.Attributes)
                .FirstOrDefaultAsync(c => c.Id == categoryId.Value && c.TenantId == tenantId, ct);

            if (cat == null)
            {
                throw new DomainException("category_not_found", $"Category '{categoryId.Value}' was not found.");
            }

            if (!cat.IsActive)
            {
                throw new DomainValidationException("category_inactive", $"Category '{cat.Name}' is inactive.");
            }

            return cat;
        }

        if (!string.IsNullOrWhiteSpace(categoryName))
        {
            var normalized = categoryName.Trim().ToLowerInvariant();
            return await db.Set<ProductCategory>()
                .Include(c => c.Attributes)
                .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Name.ToLower() == normalized, ct);
        }

        return null;
    }

    public static Dictionary<string, string> ValidateAttributes(
        ProductCategory? category,
        IReadOnlyDictionary<string, string?>? providedValues,
        IReadOnlyDictionary<string, string>? fallbackValues = null)
    {
        var merged = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (fallbackValues != null)
        {
            foreach (var (k, v) in fallbackValues)
            {
                merged[k] = v;
            }
        }

        if (providedValues != null)
        {
            foreach (var (k, v) in providedValues)
            {
                merged[k] = v;
            }
        }

        if (category != null)
        {
            return CategoryAttributeValidator.ValidateAndNormalize(category.Attributes, merged);
        }

        var plain = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in merged)
        {
            if (!string.IsNullOrWhiteSpace(k) && !string.IsNullOrWhiteSpace(v))
            {
                plain[k.Trim().ToLowerInvariant()] = v.Trim();
            }
        }

        return plain;
    }

    public static async Task EnsureSkuUniqueAsync(
        IAppDbContext db,
        Guid tenantId,
        string sku,
        Guid? excludeVariantId,
        CancellationToken ct)
    {
        var normalized = sku.Trim().ToLowerInvariant();
        var taken = await db.Set<ProductVariant>()
            .AnyAsync(
                v => v.TenantId == tenantId
                     && v.Sku.ToLower() == normalized
                     && (!excludeVariantId.HasValue || v.Id != excludeVariantId.Value),
                ct);

        if (taken)
        {
            throw new DomainException("variant_sku_taken", $"SKU '{sku.Trim()}' is already in use.");
        }
    }
}
