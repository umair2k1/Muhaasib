using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Inventory;

public static class UomResolutionHelper
{
    public static async Task<EffectiveUom> ResolveEffectiveUomAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid productId,
        Guid? productVariantId,
        CancellationToken ct)
    {
        var product = await db.Set<Product>()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == productId, ct)
            ?? throw new DomainValidationException("product_not_found", $"Product '{productId}' not found.");

        ProductVariant? variant = null;
        if (productVariantId.HasValue)
        {
            variant = await db.Set<ProductVariant>()
                .AsNoTracking()
                .FirstOrDefaultAsync(v => v.TenantId == tenantId
                    && v.Id == productVariantId.Value
                    && v.ProductId == productId, ct)
                ?? throw new DomainValidationException("variant_not_found", $"Variant '{productVariantId.Value}' not found.");
        }

        return product.ResolveEffectiveUom(variant);
    }

    public static async Task<QuantityConversionResult> ConvertToBaseAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid productId,
        Guid? productVariantId,
        decimal inputQty,
        string? inputUnit,
        bool allowZero = false,
        string fieldName = "Quantity",
        CancellationToken ct = default)
    {
        var uom = await ResolveEffectiveUomAsync(db, tenantId, productId, productVariantId, ct);
        return QuantityRules.ConvertToBase(inputQty, inputUnit, uom, allowZero, fieldName);
    }

    public static async Task<decimal> ConvertSignedDeltaToBaseAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid productId,
        Guid? productVariantId,
        decimal qtyDelta,
        string? inputUnit,
        CancellationToken ct)
    {
        QuantityRules.EnsureValidPrecision(qtyDelta, "Quantity delta");
        if (qtyDelta == 0m)
        {
            throw new DomainValidationException("invalid_qty_delta", "Quantity delta cannot be zero.");
        }

        var uom = await ResolveEffectiveUomAsync(db, tenantId, productId, productVariantId, ct);
        var converted = QuantityRules.ConvertToBase(Math.Abs(qtyDelta), inputUnit, uom, allowZero: false, "Quantity delta");
        return qtyDelta < 0m ? -converted.BaseQty : converted.BaseQty;
    }

    public static EffectiveUom ResolveEffectiveUomFromValues(
        string productUnit,
        bool productAllowDecimal,
        bool productIsSerialized,
        string? productSecondaryUnit,
        decimal? productSecondaryFactor,
        string? variantUnit,
        bool? variantAllowDecimal,
        string? variantSecondaryUnit,
        decimal? variantSecondaryFactor)
    {
        var overridesBase = !string.IsNullOrWhiteSpace(variantUnit);
        var baseUnit = overridesBase ? variantUnit! : productUnit;
        var allowDecimal = !productIsSerialized && (variantAllowDecimal ?? productAllowDecimal);

        string? secondaryUnit;
        decimal? secondaryFactor;
        if (!string.IsNullOrWhiteSpace(variantSecondaryUnit) && variantSecondaryFactor is > 0m)
        {
            secondaryUnit = variantSecondaryUnit;
            secondaryFactor = variantSecondaryFactor;
        }
        else if (overridesBase)
        {
            secondaryUnit = null;
            secondaryFactor = null;
        }
        else
        {
            secondaryUnit = productSecondaryUnit;
            secondaryFactor = productSecondaryFactor;
        }

        return new EffectiveUom(baseUnit, allowDecimal, secondaryUnit, secondaryFactor);
    }
}
