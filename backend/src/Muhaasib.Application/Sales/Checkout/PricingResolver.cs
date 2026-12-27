using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Inventory;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Tax;

namespace Muhaasib.Application.Sales.Checkout;

public class PricingResolver
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IInventoryStockService _stockService;

    public PricingResolver(IAppDbContext db, IAccessScope scope, IInventoryStockService stockService)
    {
        _db = db;
        _scope = scope;
        _stockService = stockService;
    }

    public async Task<ResolvedCartLine> ResolveAsync(
        Guid branchId,
        CheckoutCartLine line,
        CancellationToken ct,
        bool isSavingsSchemeCustomer = false,
        bool isInterState = false,
        bool forceExempt = false)
    {
        var product = await _db.Set<Product>().FirstOrDefaultAsync(p => p.Id == line.ProductId, ct)
            ?? throw new DomainValidationException("product_not_found", $"Product {line.ProductId} not found.");
        if (!product.IsActive)
            throw new DomainValidationException("product_inactive", $"Product '{product.Name}' is not active.");

        ProductVariant? variant;
        if (line.ProductVariantId.HasValue)
        {
            variant = await _db.Set<ProductVariant>()
                .AsNoTracking()
                .FirstOrDefaultAsync(v => v.Id == line.ProductVariantId.Value && v.ProductId == product.Id && v.TenantId == _scope.TenantId, ct)
                ?? throw new DomainValidationException("variant_not_found", $"Variant '{line.ProductVariantId.Value}' not found for product '{product.Name}'.");
            if (!variant.IsActive)
                throw new DomainValidationException("variant_inactive", $"Variant '{variant.Name}' is not active.");
        }
        else
        {
            variant = await _db.Set<ProductVariant>()
                .AsNoTracking()
                .Where(v => v.ProductId == product.Id && v.TenantId == _scope.TenantId && v.IsActive)
                .OrderByDescending(v => v.IsDefault)
                .FirstOrDefaultAsync(ct);
        }

        var effectiveUom = product.ResolveEffectiveUom(variant);
        var conversion = QuantityRules.ConvertToBase(line.Qty, line.Unit, effectiveUom);
        var baseQty = conversion.BaseQty;

        var targetVariantId = variant?.Id ?? line.ProductVariantId;
        var branchInv = await _db.Set<BranchInventory>()
            .Where(bi => bi.TenantId == _scope.TenantId && bi.BranchId == branchId && bi.ProductId == product.Id
                && (bi.ProductVariantId == targetVariantId || bi.ProductVariantId == null))
            .OrderByDescending(bi => bi.ProductVariantId == targetVariantId)
            .FirstOrDefaultAsync(ct);

        var priceTier = PriceTier.Normalize(line.PriceTier);
        decimal standardPrice;
        if (priceTier == PriceTier.Wholesale)
        {
            var wholesalePrice = variant?.WholesalePrice ?? product.WholesalePrice;
            if (!wholesalePrice.HasValue)
            {
                throw new DomainValidationException(
                    "wholesale_price_not_configured",
                    $"Wholesale price is not configured for '{product.Name}'.");
            }
            standardPrice = wholesalePrice.Value;
        }
        else if (priceTier == PriceTier.Exchange)
        {
            var exchangePrice = variant?.ExchangePrice ?? product.ExchangePrice;
            if (!exchangePrice.HasValue)
            {
                throw new DomainValidationException(
                    "exchange_price_not_configured",
                    $"Exchange price is not configured for '{product.Name}'.");
            }
            standardPrice = exchangePrice.Value;
        }
        else
        {
            var retailPrice = variant?.SellPrice ?? product.SellPrice;
            standardPrice = branchInv?.ResolveSellPrice(retailPrice) ?? retailPrice;
        }

        var minimumSellingPrice = variant?.MinimumSellingPrice ?? product.MinimumSellingPrice;
        var savingsSpecialPrice = (isSavingsSchemeCustomer && priceTier == PriceTier.Retail && !line.IsGift)
            ? (variant?.SavingsSpecialPrice ?? product.SavingsSpecialPrice)
            : null;
        var isSavingsSpecialPriceApplied = savingsSpecialPrice.HasValue
            && (!line.OverridePricePerUnit.HasValue || line.OverridePricePerUnit.Value == savingsSpecialPrice.Value);
        decimal baseUnitPrice = line.OverridePricePerUnit ?? savingsSpecialPrice ?? standardPrice;
        bool hasLineDiscount = !line.IsGift && (line.DiscountAmount is > 0m || line.DiscountPercent is > 0m);
        decimal lineGross = Money.Round2(baseUnitPrice * baseQty);
        decimal lineDiscountAmount = 0m;
        decimal lineDiscountPercent = 0m;

        if (!line.IsGift)
        {
            if (line.DiscountAmount is > 0m && line.DiscountPercent is > 0m)
            {
                throw new DomainValidationException(
                    "invalid_line_discount",
                    $"Specify either DiscountAmount or DiscountPercent for '{product.Name}', not both.");
            }
            if (line.DiscountAmount is < 0m)
            {
                throw new DomainValidationException(
                    "invalid_line_discount",
                    $"DiscountAmount for '{product.Name}' cannot be negative.");
            }
            if (line.DiscountPercent is < 0m or > 100m)
            {
                throw new DomainValidationException(
                    "invalid_line_discount",
                    $"DiscountPercent for '{product.Name}' must be between 0 and 100.");
            }
            if (line.DiscountPercent.HasValue && decimal.Round(line.DiscountPercent.Value, 2) != line.DiscountPercent.Value)
            {
                throw new DomainValidationException(
                    "invalid_line_discount",
                    $"DiscountPercent for '{product.Name}' cannot have more than 2 decimal places.");
            }

            if (line.DiscountPercent is > 0m)
            {
                lineDiscountPercent = line.DiscountPercent.Value;
                lineDiscountAmount = Muhaasib.Domain.Common.Money.Round2(lineGross * lineDiscountPercent / 100m);
            }
            else if (line.DiscountAmount is > 0m)
            {
                if (line.DiscountAmount.Value > lineGross)
                {
                    throw new DomainValidationException(
                        "discount_exceeds_line_total",
                        $"Discount amount {line.DiscountAmount.Value:F2} exceeds line total {lineGross:F2} for '{product.Name}'.");
                }
                lineDiscountAmount = Muhaasib.Domain.Common.Money.Round2(line.DiscountAmount.Value);
                lineDiscountPercent = lineGross > 0m
                    ? Muhaasib.Domain.Common.Money.Round2(lineDiscountAmount * 100m / lineGross)
                    : 0m;
            }
        }

        bool hasAppliedLineDiscount = !line.IsGift && lineDiscountAmount > 0m;
        decimal netLineTotal = line.IsGift
            ? 0m
            : hasAppliedLineDiscount
                ? Money.Round2(lineGross - lineDiscountAmount)
                : lineGross;
        decimal pricePerUnit = line.IsGift || !hasAppliedLineDiscount
            ? baseUnitPrice
            : (baseQty > 0m ? Money.Round2(netLineTotal / baseQty) : baseUnitPrice);

        Guid? imeiRowId = null;
        var resolvedCosts = new List<decimal>();
        var serialUnits = new List<ResolvedSerialUnit>();

        var requestedSerials = new List<string>();
        if (!string.IsNullOrWhiteSpace(line.Imei))
            requestedSerials.Add(line.Imei.Trim());
        if (line.SerialNumbers is { Count: > 0 })
        {
            foreach (var sn in line.SerialNumbers)
            {
                if (!string.IsNullOrWhiteSpace(sn))
                    requestedSerials.Add(sn.Trim());
            }
        }

        if (requestedSerials.Count > baseQty)
            throw new DomainValidationException("too_many_serials",
                $"Provided {requestedSerials.Count} serial numbers for '{product.Name}', but line quantity is {QuantityRules.Format(baseQty, conversion.BaseUnit)}.");

        var seenSerials = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var serial in requestedSerials)
        {
            if (serial.Contains('\0'))
                throw new DomainValidationException("invalid_serial_number", "Serial number cannot contain NUL characters.");

            if (!seenSerials.Add(serial))
                throw new DomainValidationException("duplicate_serial_in_line",
                    $"Duplicate serial number '{serial}' on the same cart line.");

            var imeiSnapshot = await _stockService.LoadImeiForSaleAsync(branchId, serial, ct);
            if (imeiSnapshot.ProductId != product.Id)
                throw new DomainValidationException("imei_product_mismatch",
                    $"IMEI {serial} does not belong to product '{product.Name}'.");

            serialUnits.Add(new ResolvedSerialUnit(serial, imeiSnapshot.Id));
            imeiRowId ??= imeiSnapshot.Id;
            if (imeiSnapshot.PurchasePrice.HasValue)
                resolvedCosts.Add(imeiSnapshot.PurchasePrice.Value);
        }

        decimal? costBasis;
        if (resolvedCosts.Count > 0)
        {
            costBasis = Math.Round(resolvedCosts.Average(), 2, MidpointRounding.AwayFromZero);
        }
        else
        {
            var pooledCost = await _stockService.GetPooledAverageCostAsync(
                product.Id, line.ProductVariantId, ct, branchId);
            costBasis = pooledCost > 0m ? pooledCost : null;
        }

        if (forceExempt && !line.IsGift && product.IsTaxable && product.GstRate > 0m)
        {
            throw new DomainValidationException(
                "bill_of_supply_requires_exempt_items",
                $"Taxable product '{product.Name}' ({product.GstRate:0.##}% GST) cannot be billed on a Bill of Supply. Issue a GST Tax Invoice instead.");
        }

        var isLineTaxable = !line.IsGift && product.IsTaxable && !forceExempt && product.GstRate > 0m;
        var tax = line.IsGift
            ? LineTax.Zero
            : isLineTaxable
                ? TaxEngine.StandardGst(netLineTotal, product.GstRate, isInterState)
                : TaxEngine.Exempt(netLineTotal);
        var effectiveImeiDisplay = serialUnits.Count > 0
            ? string.Join(", ", serialUnits.Select(u => u.SerialNumber))
            : line.Imei;

        return new ResolvedCartLine(
            product.Id,
            product.Name,
            product.Category ?? "Uncategorized",
            baseQty,
            pricePerUnit,
            costBasis,
            product.HsnCode,
            isLineTaxable ? product.GstRate : 0m,
            line.IsGift,
            effectiveImeiDisplay,
            imeiRowId,
            tax.Taxable,
            tax.Cgst,
            tax.Sgst,
            variant?.Id,
            priceTier,
            standardPrice,
            minimumSellingPrice,
            product.IsSerialized,
            product.WarrantyMonths,
            product.RequiresSerialForWarranty,
            serialUnits,
            ListPricePerUnit: standardPrice,
            DiscountAmount: lineDiscountAmount,
            DiscountPercent: lineDiscountPercent,
            NetLineTotal: netLineTotal,
            IsSavingsSpecialPriceApplied: isSavingsSpecialPriceApplied,
            SavingsSpecialPriceSnapshot: isSavingsSpecialPriceApplied ? savingsSpecialPrice : null,
            OverridePricePerUnit: line.OverridePricePerUnit,
            UnitOfMeasure: conversion.BaseUnit,
            EnteredQty: conversion.EnteredQty,
            EnteredUnit: conversion.EnteredUnit,
            LineIgst: tax.Igst,
            IsTaxable: isLineTaxable);
    }
}
