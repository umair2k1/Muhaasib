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
    : IRequest<BarcodeLookupResponseDto>, IRequiresPermission, INonTransactionalRequest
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

        // 1. Short read-only transaction so no DB connection/transaction is held open during outbound HTTP calls.
        BarcodeLookupResponseDto? immediateResult;
        bool smartConsumerAllowed;
        var now = _clock.GetUtcNow();

        await using (var readTx = _db.Database.CurrentTransaction is null
            ? await _db.Database.BeginTransactionAsync(ct)
            : null)
        {
            if (readTx is not null)
            {
                await _db.ExecuteRawSqlAsync("SET LOCAL transaction_read_only = on", Array.Empty<object>(), ct);
            }

            // Check tenant's own product catalogue first (instant, authoritative, includes exact HSN/MRP/rates).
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

            var barcodeSettings = await BarcodeSettingsHelper.LoadAsync(_db, _scope.TenantId, ct);
            smartConsumerAllowed = _options.AllowSmartConsumerFeatureFlag && barcodeSettings.EnableSmartConsumerLookup;

            if (local is not null)
            {
                immediateResult = new BarcodeLookupResponseDto(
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
            else
            {
                // Check cached external lookup result (avoids hammering free/rate-limited APIs).
                var cached = await _db.Set<ExternalBarcodeCache>().AsNoTracking()
                    .FirstOrDefaultAsync(c => c.TenantId == _scope.TenantId && c.NormalizedBarcode == normalized, ct);

                var staleMissBeforeOptIn = cached is not null
                    && !cached.Found
                    && smartConsumerAllowed
                    && string.Equals(cached.SourceProvider, OpenApiMissSource, StringComparison.Ordinal);

                immediateResult = !request.Refresh && cached is not null && cached.ExpiresAt > now && !staleMissBeforeOptIn
                    ? MapCachedResponse(cached, smartConsumerAllowed)
                    : null;
            }

            if (readTx is not null)
            {
                await readTx.CommitAsync(ct);
            }
        }

        if (immediateResult is not null)
        {
            return immediateResult;
        }

        // 2. Query enabled external providers in priority order with NO DB transaction held open.
        ExternalBarcodeHit? hit = null;
        var hadTransientFailure = false;
        foreach (var provider in _providers
            .Where(p => p.IsEnabled && (!p.RequiresTenantOptIn || smartConsumerAllowed))
            .OrderBy(p => p.Priority))
        {
            var result = await provider.LookupAsync(normalized, ct);
            if (result.Status == ExternalBarcodeLookupStatus.Found
                && result.Hit is not null
                && !string.IsNullOrWhiteSpace(result.Hit.ProductName))
            {
                hit = result.Hit;
                break;
            }
            if (result.Status == ExternalBarcodeLookupStatus.TransientFailure)
            {
                hadTransientFailure = true;
            }
        }

        // Do NOT cache transient failures (5xx/429/timeout/parse error) as 7-day misses.
        if (hit is null && hadTransientFailure)
        {
            return new BarcodeLookupResponseDto(
                Barcode: raw,
                Found: false,
                Source: "PROVIDER_UNAVAILABLE",
                Cached: false,
                Message: "External barcode lookup providers are temporarily unavailable. Please retry or enter details manually.");
        }

        var suggestion = hit is not null
            ? HsnReferenceCatalog.Suggest(hit.ProductName, hit.Brand, hit.CategoryHint)
            : null;
        var hasProviderHsn = !string.IsNullOrWhiteSpace(hit?.HsnCode);
        var hsnCode = hasProviderHsn ? hit!.HsnCode!.Trim() : suggestion?.HsnCode;
        var gstRate = hit?.GstRate ?? suggestion?.DefaultGstRate;
        var gstSuggested = hit is not null && hit.GstRate is null && suggestion?.DefaultGstRate is not null;
        var hsnSuggested = (!hasProviderHsn && suggestion is not null) || gstSuggested;
        var found = hit is not null;
        var sourceProvider = hit?.SourceProvider ?? (smartConsumerAllowed ? OpenApiWithSmartConsumerMissSource : OpenApiMissSource);
        var expiresAt = found
            ? now.AddDays(Math.Max(1, _options.CacheHitTtlDays))
            : now.AddDays(Math.Max(1, _options.CacheMissTtlDays));

        // 3. Short write transaction to persist the lookup outcome; gracefully handle concurrent insert races (23505).
        try
        {
            await using var writeTx = _db.Database.CurrentTransaction is null
                ? await _db.Database.BeginTransactionAsync(ct)
                : null;

            var existing = await _db.Set<ExternalBarcodeCache>()
                .FirstOrDefaultAsync(c => c.TenantId == _scope.TenantId && c.NormalizedBarcode == normalized, ct);

            if (existing is null)
            {
                var created = ExternalBarcodeCache.Create(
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
                await _db.Set<ExternalBarcodeCache>().AddAsync(created, ct);
            }
            else
            {
                existing.Refresh(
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
            if (writeTx is not null)
            {
                await writeTx.CommitAsync(ct);
            }
        }
        catch (DbUpdateException dbEx) when (IsUniqueConstraintViolation(dbEx))
        {
            _db.ChangeTracker.Clear();
            await using var rereadTx = _db.Database.CurrentTransaction is null
                ? await _db.Database.BeginTransactionAsync(ct)
                : null;
            if (rereadTx is not null)
            {
                await _db.ExecuteRawSqlAsync("SET LOCAL transaction_read_only = on", Array.Empty<object>(), ct);
            }
            var winner = await _db.Set<ExternalBarcodeCache>().AsNoTracking()
                .FirstOrDefaultAsync(c => c.TenantId == _scope.TenantId && c.NormalizedBarcode == normalized, ct);
            if (rereadTx is not null)
            {
                await rereadTx.CommitAsync(ct);
            }
            if (winner is not null)
            {
                return MapCachedResponse(winner, smartConsumerAllowed);
            }
        }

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

    private static BarcodeLookupResponseDto MapCachedResponse(ExternalBarcodeCache cached, bool smartConsumerAllowed)
    {
        var hsnMatch = !string.IsNullOrWhiteSpace(cached.ProductName)
            ? HsnReferenceCatalog.Suggest(cached.ProductName, cached.Brand, cached.CategoryHint)
            : null;
        var resolvedHsn = cached.HsnFromProvider
            ? cached.SuggestedHsnCode
            : cached.SuggestedHsnCode ?? hsnMatch?.HsnCode;
        var resolvedGst = cached.SuggestedGstRate ?? hsnMatch?.DefaultGstRate;
        var gstSuggested = cached.SuggestedGstRate is null && hsnMatch?.DefaultGstRate is not null;
        var isSuggested = (!cached.HsnFromProvider && (cached.SuggestedHsnCode is not null || hsnMatch is not null))
            || gstSuggested;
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

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        var inner = ex.InnerException;
        if (inner is null) return false;
        var sqlState = inner.GetType().GetProperty("SqlState")?.GetValue(inner) as string;
        return string.Equals(sqlState, "23505", StringComparison.Ordinal);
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
