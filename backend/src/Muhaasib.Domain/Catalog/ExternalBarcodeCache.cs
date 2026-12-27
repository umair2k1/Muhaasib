using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Catalog;

/// <summary>
/// Tenant-scoped cache for external open-API barcode lookup hits and negative misses.
/// Avoids repeatedly hitting rate-limited third-party endpoints across shop devices.
/// </summary>
public class ExternalBarcodeCache
{
    public const int MaxBarcodeLength = 64;
    public const int MaxProductNameLength = 250;
    public const int MaxBrandLength = 120;
    public const int MaxCategoryHintLength = 200;
    public const int MaxSubCategoryLength = 120;
    public const int MaxManufacturerLength = 200;
    public const int MaxCountryLength = 100;
    public const int MaxQuantityLabelLength = 80;
    public const int MaxHsnLength = 32;
    public const int MaxProviderLength = 64;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string NormalizedBarcode { get; private set; } = default!;
    public string RawBarcode { get; private set; } = default!;
    public bool Found { get; private set; }
    public string? ProductName { get; private set; }
    public string? Brand { get; private set; }
    public string? CategoryHint { get; private set; }
    public string? SubCategory { get; private set; }
    public string? Manufacturer { get; private set; }
    public string? CountryOfOrigin { get; private set; }
    public string? QuantityLabel { get; private set; }
    public string? SuggestedHsnCode { get; private set; }
    public decimal? SuggestedGstRate { get; private set; }
    public bool HsnFromProvider { get; private set; }
    public decimal? Mrp { get; private set; }
    public bool? IsVerified { get; private set; }
    public string SourceProvider { get; private set; } = default!;
    public DateTimeOffset FetchedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }

    private ExternalBarcodeCache() { }

    public static ExternalBarcodeCache Create(
        Guid tenantId,
        string rawBarcode,
        bool found,
        string sourceProvider,
        DateTimeOffset fetchedAt,
        DateTimeOffset expiresAt,
        string? productName = null,
        string? brand = null,
        string? categoryHint = null,
        string? quantityLabel = null,
        string? suggestedHsnCode = null,
        decimal? suggestedGstRate = null,
        string? subCategory = null,
        string? manufacturer = null,
        string? countryOfOrigin = null,
        bool hsnFromProvider = false,
        decimal? mrp = null,
        bool? isVerified = null)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("TenantId is required.", nameof(tenantId));

        var trimmed = (rawBarcode ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length > MaxBarcodeLength || trimmed.Contains('\0'))
            throw new DomainValidationException("barcode_lookup_invalid", "Barcode is invalid or too long.");

        if (string.IsNullOrWhiteSpace(sourceProvider))
            throw new ArgumentException("SourceProvider is required.", nameof(sourceProvider));

        return new ExternalBarcodeCache
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            RawBarcode = trimmed,
            NormalizedBarcode = ProductBarcode.Normalize(trimmed),
            Found = found,
            ProductName = Truncate(productName, MaxProductNameLength),
            Brand = Truncate(brand, MaxBrandLength),
            CategoryHint = Truncate(categoryHint, MaxCategoryHintLength),
            SubCategory = Truncate(subCategory, MaxSubCategoryLength),
            Manufacturer = Truncate(manufacturer, MaxManufacturerLength),
            CountryOfOrigin = Truncate(countryOfOrigin, MaxCountryLength),
            QuantityLabel = Truncate(quantityLabel, MaxQuantityLabelLength),
            SuggestedHsnCode = Truncate(suggestedHsnCode, MaxHsnLength),
            SuggestedGstRate = NormalizeOptionalPercent(suggestedGstRate),
            HsnFromProvider = hsnFromProvider,
            Mrp = NormalizeOptionalMoney(mrp),
            IsVerified = isVerified,
            SourceProvider = Truncate(sourceProvider, MaxProviderLength)!,
            FetchedAt = fetchedAt,
            ExpiresAt = expiresAt
        };
    }

    public void Refresh(
        bool found,
        string sourceProvider,
        DateTimeOffset fetchedAt,
        DateTimeOffset expiresAt,
        string? productName,
        string? brand,
        string? categoryHint,
        string? quantityLabel,
        string? suggestedHsnCode,
        decimal? suggestedGstRate,
        string? subCategory = null,
        string? manufacturer = null,
        string? countryOfOrigin = null,
        bool hsnFromProvider = false,
        decimal? mrp = null,
        bool? isVerified = null)
    {
        Found = found;
        SourceProvider = Truncate(sourceProvider, MaxProviderLength)!;
        FetchedAt = fetchedAt;
        ExpiresAt = expiresAt;
        ProductName = Truncate(productName, MaxProductNameLength);
        Brand = Truncate(brand, MaxBrandLength);
        CategoryHint = Truncate(categoryHint, MaxCategoryHintLength);
        SubCategory = Truncate(subCategory, MaxSubCategoryLength);
        Manufacturer = Truncate(manufacturer, MaxManufacturerLength);
        CountryOfOrigin = Truncate(countryOfOrigin, MaxCountryLength);
        QuantityLabel = Truncate(quantityLabel, MaxQuantityLabelLength);
        SuggestedHsnCode = Truncate(suggestedHsnCode, MaxHsnLength);
        SuggestedGstRate = NormalizeOptionalPercent(suggestedGstRate);
        HsnFromProvider = hsnFromProvider;
        Mrp = NormalizeOptionalMoney(mrp);
        IsVerified = isVerified;
    }

    private static decimal? NormalizeOptionalMoney(decimal? value)
        => value.HasValue && value.Value >= 0m ? decimal.Round(value.Value, 2, MidpointRounding.AwayFromZero) : null;

    private static decimal? NormalizeOptionalPercent(decimal? value)
        => value.HasValue && value.Value >= 0m && value.Value <= 100m
            ? decimal.Round(value.Value, 2, MidpointRounding.AwayFromZero)
            : null;

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var clean = value.Trim().Replace("\0", string.Empty);
        return clean.Length <= maxLength ? clean : clean[..maxLength];
    }
}
