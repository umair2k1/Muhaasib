namespace Muhaasib.Application.Catalog.Barcodes;

public sealed class BarcodeLookupOptions
{
    public const string SectionName = "BarcodeLookup";

    public bool EnableOpenFactsProviders { get; set; } = true;
    public bool EnableUpcItemDbTrial { get; set; } = true;
    public string? UpcItemDbUserKey { get; set; }
    public string? UpcItemDbKeyType { get; set; } = "3scale";
    public bool AllowSmartConsumerFeatureFlag { get; set; } = true;
    public int TimeoutSeconds { get; set; } = 4;
    public int CacheHitTtlDays { get; set; } = 30;
    public int CacheMissTtlDays { get; set; } = 7;
    public string UserAgent { get; set; } = "Muhaasib/1.0";
}

public sealed record ExternalBarcodeHit(
    string SourceProvider,
    string ProductName,
    string? Brand = null,
    string? CategoryHint = null,
    string? QuantityLabel = null,
    string? SubCategory = null,
    string? Manufacturer = null,
    string? CountryOfOrigin = null,
    string? HsnCode = null,
    decimal? GstRate = null,
    decimal? Mrp = null,
    bool? IsVerified = null);

public enum ExternalBarcodeLookupStatus
{
    NotFound,
    Found,
    TransientFailure
}

public sealed record ExternalBarcodeLookupResult(
    ExternalBarcodeLookupStatus Status,
    ExternalBarcodeHit? Hit = null)
{
    public static ExternalBarcodeLookupResult Found(ExternalBarcodeHit hit)
        => new(ExternalBarcodeLookupStatus.Found, hit);

    public static ExternalBarcodeLookupResult NotFound()
        => new(ExternalBarcodeLookupStatus.NotFound);

    public static ExternalBarcodeLookupResult TransientFailure()
        => new(ExternalBarcodeLookupStatus.TransientFailure);
}

public interface IBarcodeLookupProvider
{
    string ProviderName { get; }
    int Priority { get; }
    bool IsEnabled { get; }
    bool RequiresTenantOptIn => false;
    Task<ExternalBarcodeLookupResult> LookupAsync(string normalizedBarcode, CancellationToken ct);
}

public sealed record BarcodeLookupResponseDto(
    string Barcode,
    bool Found,
    string Source,
    Guid? MatchedProductId = null,
    Guid? MatchedProductVariantId = null,
    string? ProductName = null,
    string? VariantName = null,
    string? Brand = null,
    string? Category = null,
    string? SubCategory = null,
    string? Manufacturer = null,
    string? CountryOfOrigin = null,
    string? QuantityLabel = null,
    string? HsnCode = null,
    decimal? GstRate = null,
    bool HsnSuggested = false,
    string? HsnSuggestionConfidence = null,
    string? HsnSuggestionDescription = null,
    bool? IsVerified = null,
    decimal? PurchasePrice = null,
    decimal? SellPrice = null,
    decimal? Mrp = null,
    decimal? ExchangePrice = null,
    string? UnitOfMeasure = null,
    bool Cached = false,
    string? Message = null);
