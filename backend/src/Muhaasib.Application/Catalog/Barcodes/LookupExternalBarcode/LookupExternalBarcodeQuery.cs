using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Catalog.Barcodes.LookupExternalBarcode;

public sealed record LookupExternalBarcodeQuery(string Code, bool Refresh = false)
    : IRequest<BarcodeLookupResponseDto>, IRequiresPermission
{
    public string RequiredPermission => PermissionCatalog.PurchasesManage;
}

public sealed class LookupExternalBarcodeValidator : AbstractValidator<LookupExternalBarcodeQuery>
{
    public LookupExternalBarcodeValidator()
    {
        RuleFor(x => x.Code)
            .NotEmpty()
            .WithErrorCode("barcode_lookup_invalid")
            .MaximumLength(ExternalBarcodeCache.MaxBarcodeLength)
            .WithErrorCode("barcode_lookup_invalid")
            .Must(c => !c.Contains('\0'))
            .WithErrorCode("barcode_lookup_invalid");
    }
}

public sealed class LookupExternalBarcodeHandler
    : IRequestHandler<LookupExternalBarcodeQuery, BarcodeLookupResponseDto>
{
    private const string OpenApiMissSource = "OPEN_API_MISS";
    private const string OpenApiWithSmartConsumerMissSource = "OPEN_API_SC_MISS";

    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IEnumerable<IBarcodeLookupProvider> _providers;
    private readonly BarcodeLookupOptions _options;
    private readonly TimeProvider _clock;

    public LookupExternalBarcodeHandler(
        IAppDbContext db,
        IAccessScope scope,
        IEnumerable<IBarcodeLookupProvider> providers,
        IOptions<BarcodeLookupOptions> options,
        TimeProvider clock)
    {
        _db = db;
        _scope = scope;
        _providers = providers;
        _options = options.Value;
        _clock = clock;
    }

    public async Task<BarcodeLookupResponseDto> Handle(LookupExternalBarcodeQuery request, CancellationToken ct)
    {
        var raw = (request.Code ?? string.Empty).Trim();
        var normalized = ProductBarcode.Normalize(raw);
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Length > ExternalBarcodeCache.MaxBarcodeLength || normalized.Contains('\0'))
        {
            throw new DomainValidationException("barcode_lookup_invalid", "Enter a valid barcode (1-64 characters).");
        }

        // 1. Check tenant's own product catalogue first (instant, authoritative, includes exact HSN/MRP/rates).
        var local = await (
            from b in _db.Set<ProductBarcode>().AsNoTracking()
            join v in _db.Set<ProductVariant>().AsNoTracking() on b.ProductVariantId equals v.Id
            join p in _db.Set<Product>().AsNoTracking() on b.ProductId equals p.Id
            where b.TenantId == _scope.TenantId
                  && b.NormalizedBarcode == normalized
                  && v.IsActive
                  && p.IsActive
            orderby b.IsPrimary descending, v.IsDefault descending
            select new
            {
                b.Barcode,
                ProductId = p.Id,
                ProductName = p.Name,
                VariantId = v.Id,
                VariantName = v.Name,
                p.Category,
                p.HsnCode,
                p.GstRate,
                PurchasePrice = v.PurchasePrice,
                SellPrice = v.SellPrice,
                Mrp = v.Mrp ?? p.Mrp,
                ExchangePrice = v.ExchangePrice ?? p.ExchangePrice,
                UnitOfMeasure = v.UnitOfMeasure ?? p.UnitOfMeasure
            }).FirstOrDefaultAsync(ct);

        if (local is not null)
        {
            return new BarcodeLookupResponseDto(
                Barcode: local.Barcode,
                Found: true,
                Source: "LOCAL",
                MatchedProductId: local.ProductId,
                MatchedProductVariantId: local.VariantId,
                ProductName: local.ProductName,
                VariantName: local.VariantName,
                Category: local.Category,
                HsnCode: local.HsnCode,
                GstRate: local.GstRate,
                HsnSuggested: false,
                PurchasePrice: local.PurchasePrice,
                SellPrice: local.SellPrice,
                Mrp: local.Mrp,
                ExchangePrice: local.ExchangePrice,
                UnitOfMeasure: local.UnitOfMeasure,
                Cached: true);
        }

        var now = _clock.GetUtcNow();
        var barcodeSettings = await BarcodeSettingsHelper.LoadAsync(_db, _scope.TenantId, ct);
        var smartConsumerAllowed = _options.AllowSmartConsumerFeatureFlag && barcodeSettings.EnableSmartConsumerLookup;

        // 2. Check cached external lookup result (avoids hammering free/rate-limited APIs).
        var cached = await _db.Set<ExternalBarcodeCache>()
            .FirstOrDefaultAsync(c => c.TenantId == _scope.TenantId && c.NormalizedBarcode == normalized, ct);

        var staleMissBeforeOptIn = cached is not null
            && !cached.Found
            && smartConsumerAllowed
            && string.Equals(cached.SourceProvider, OpenApiMissSource, StringComparison.Ordinal);

        if (!request.Refresh && cached is not null && cached.ExpiresAt > now && !staleMissBeforeOptIn)
        {
            var hsnMatch = !string.IsNullOrWhiteSpace(cached.ProductName)
                ? HsnReferenceCatalog.Suggest(cached.ProductName, cached.Brand, cached.CategoryHint)
                : null;
            var resolvedHsn = cached.HsnFromProvider
                ? cached.SuggestedHsnCode
                : cached.SuggestedHsnCode ?? hsnMatch?.HsnCode;
            var resolvedGst = cached.SuggestedGstRate ?? hsnMatch?.DefaultGstRate;
            var isSuggested = !cached.HsnFromProvider && (cached.SuggestedHsnCode is not null || hsnMatch is not null);
            return new BarcodeLookupResponseDto(
                Barcode: cached.RawBarcode,
                Found: cached.Found,
                Source: cached.SourceProvider,
                ProductName: cached.ProductName,
                Brand: cached.Brand,
                Category: cached.CategoryHint,
                SubCategory: cached.SubCategory,
                Manufacturer: cached.Manufacturer,
                CountryOfOrigin: cached.CountryOfOrigin,
                QuantityLabel: cached.QuantityLabel,
                HsnCode: resolvedHsn,
                GstRate: resolvedGst,
                HsnSuggested: isSuggested,
                HsnSuggestionConfidence: isSuggested ? hsnMatch?.Confidence : null,
                HsnSuggestionDescription: isSuggested ? hsnMatch?.Description : null,
                IsVerified: cached.IsVerified,
                Mrp: cached.Mrp,
                Cached: true,
                Message: cached.Found ? null : BuildMissMessage(smartConsumerAllowed));
        }

        // 3. Query enabled external providers in priority order; opt-in providers run only when tenant enabled.
        ExternalBarcodeHit? hit = null;
        foreach (var provider in _providers
            .Where(p => p.IsEnabled && (!p.RequiresTenantOptIn || smartConsumerAllowed))
            .OrderBy(p => p.Priority))
        {
            hit = await provider.LookupAsync(normalized, ct);
            if (hit is not null && !string.IsNullOrWhiteSpace(hit.ProductName))
                break;
            hit = null;
        }

        var suggestion = hit is not null
            ? HsnReferenceCatalog.Suggest(hit.ProductName, hit.Brand, hit.CategoryHint)
            : null;
        var hasProviderHsn = !string.IsNullOrWhiteSpace(hit?.HsnCode);
        var hsnCode = hasProviderHsn ? hit!.HsnCode!.Trim() : suggestion?.HsnCode;
        var gstRate = hit?.GstRate ?? suggestion?.DefaultGstRate;
        var hsnSuggested = !hasProviderHsn && suggestion is not null;
        var found = hit is not null;
        var sourceProvider = hit?.SourceProvider ?? (smartConsumerAllowed ? OpenApiWithSmartConsumerMissSource : OpenApiMissSource);
        var expiresAt = found
            ? now.AddDays(Math.Max(1, _options.CacheHitTtlDays))
            : now.AddDays(Math.Max(1, _options.CacheMissTtlDays));

        if (cached is null)
        {
            cached = ExternalBarcodeCache.Create(
                tenantId: _scope.TenantId,
                rawBarcode: raw,
                found: found,
                sourceProvider: sourceProvider,
                fetchedAt: now,
                expiresAt: expiresAt,
                productName: hit?.ProductName,
                brand: hit?.Brand,
                categoryHint: hit?.CategoryHint,
                quantityLabel: hit?.QuantityLabel,
                suggestedHsnCode: hsnCode,
                suggestedGstRate: gstRate,
                subCategory: hit?.SubCategory,
                manufacturer: hit?.Manufacturer,
                countryOfOrigin: hit?.CountryOfOrigin,
                hsnFromProvider: hasProviderHsn,
                mrp: hit?.Mrp,
                isVerified: hit?.IsVerified);
            await _db.Set<ExternalBarcodeCache>().AddAsync(cached, ct);
        }
        else
        {
            cached.Refresh(
                found: found,
                sourceProvider: sourceProvider,
                fetchedAt: now,
                expiresAt: expiresAt,
                productName: hit?.ProductName,
                brand: hit?.Brand,
                categoryHint: hit?.CategoryHint,
                quantityLabel: hit?.QuantityLabel,
                suggestedHsnCode: hsnCode,
                suggestedGstRate: gstRate,
                subCategory: hit?.SubCategory,
                manufacturer: hit?.Manufacturer,
                countryOfOrigin: hit?.CountryOfOrigin,
                hsnFromProvider: hasProviderHsn,
                mrp: hit?.Mrp,
                isVerified: hit?.IsVerified);
        }

        await _db.SaveChangesAsync(ct);

        return new BarcodeLookupResponseDto(
            Barcode: raw,
            Found: found,
            Source: sourceProvider,
            ProductName: hit?.ProductName,
            Brand: hit?.Brand,
            Category: hit?.CategoryHint,
            SubCategory: hit?.SubCategory,
            Manufacturer: hit?.Manufacturer,
            CountryOfOrigin: hit?.CountryOfOrigin,
            QuantityLabel: hit?.QuantityLabel,
            HsnCode: hsnCode,
            GstRate: gstRate,
            HsnSuggested: hsnSuggested,
            HsnSuggestionConfidence: hsnSuggested ? suggestion?.Confidence : null,
            HsnSuggestionDescription: hsnSuggested ? suggestion?.Description : null,
            IsVerified: hit?.IsVerified,
            Mrp: hit?.Mrp,
            Cached: false,
            Message: found ? null : BuildMissMessage(smartConsumerAllowed));
    }

    private static string BuildMissMessage(bool smartConsumerAllowed)
        => smartConsumerAllowed
            ? "Barcode was not found in Smart Consumer or open product databases. Enter details manually."
            : "Barcode was not found in open product databases. Enter details manually or look up on Smart Consumer.";
}

public sealed record SearchHsnQuery(string? Q, int Limit = 25)
    : IRequest<IReadOnlyList<HsnReferenceItem>>, IReadOnlyRequest;

public sealed class SearchHsnHandler : IRequestHandler<SearchHsnQuery, IReadOnlyList<HsnReferenceItem>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public SearchHsnHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<IReadOnlyList<HsnReferenceItem>> Handle(SearchHsnQuery request, CancellationToken ct)
    {
        var limit = Math.Clamp(request.Limit, 1, 50);
        var trimmed = (request.Q ?? string.Empty).Trim();

        // Surface HSN codes already verified in the tenant's own products first.
        var tenantQuery = _db.Set<Product>().AsNoTracking()
            .Where(p => p.TenantId == _scope.TenantId && p.HsnCode != null && p.HsnCode != "");
        if (!string.IsNullOrEmpty(trimmed))
        {
            var pattern = $"%{trimmed.ToLowerInvariant()}%";
            tenantQuery = tenantQuery.Where(p =>
                EF.Functions.Like(p.HsnCode!.ToLower(), pattern)
                || EF.Functions.Like(p.Name.ToLower(), pattern));
        }

        var tenantRows = await tenantQuery
            .Select(p => new { p.HsnCode, p.Name, p.GstRate })
            .Take(20)
            .ToListAsync(ct);

        var combined = new List<HsnReferenceItem>(limit);
        var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var grp in tenantRows
            .Where(r => !string.IsNullOrWhiteSpace(r.HsnCode))
            .GroupBy(r => r.HsnCode!.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            var first = grp.First();
            if (seenCodes.Add(grp.Key))
            {
                combined.Add(new HsnReferenceItem(
                    HsnCode: grp.Key,
                    Description: $"Used by: {first.Name}",
                    DefaultGstRate: first.GstRate,
                    Keywords: [],
                    Source: "CATALOG"));
            }
        }

        foreach (var refItem in HsnReferenceCatalog.Search(trimmed, limit))
        {
            if (combined.Count >= limit) break;
            if (seenCodes.Add(refItem.HsnCode))
            {
                combined.Add(refItem);
            }
        }

        return combined;
    }
}
