using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Catalog;

public static class BarcodeTypes
{
    public const string Manufacturer = "Manufacturer";
    public const string Internal = "Internal";

    public static bool IsValid(string? value) =>
        string.Equals(value, Manufacturer, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(value, Internal, StringComparison.OrdinalIgnoreCase);

    public static string Normalize(string? value) =>
        string.Equals(value?.Trim(), Internal, StringComparison.OrdinalIgnoreCase)
            ? Internal
            : Manufacturer;
}

public static class BarcodeFormats
{
    public const string Code128 = "CODE128";
    public const string Ean13 = "EAN13";
    public const string UpcA = "UPC_A";
    public const string Qr = "QR";
    public const string Custom = "CUSTOM";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Code128, Ean13, UpcA, Qr, Custom
    };

    public static string Normalize(string? value, string defaultFormat = Code128)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            return defaultFormat;

        foreach (var f in All)
        {
            if (string.Equals(f, trimmed, StringComparison.OrdinalIgnoreCase))
                return f;
        }

        throw new DomainValidationException(
            "invalid_barcode_format",
            $"Unsupported barcode format '{trimmed}'. Allowed: {string.Join(", ", All)}.");
    }
}

public class ProductBarcode
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid ProductVariantId { get; private set; }
    public string Barcode { get; private set; } = default!;
    public string NormalizedBarcode { get; private set; } = default!;
    public string BarcodeType { get; private set; } = BarcodeTypes.Manufacturer;
    public string Format { get; private set; } = BarcodeFormats.Code128;
    public bool IsPrimary { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedByUserId { get; private set; }

    private ProductBarcode() { }

    public static ProductBarcode Create(
        Guid tenantId,
        Guid productId,
        Guid productVariantId,
        string barcode,
        string barcodeType,
        string? format = null,
        bool isPrimary = false,
        Guid? createdByUserId = null,
        DateTimeOffset? createdAt = null)
    {
        var validBarcode = ValidateAndTrimBarcode(barcode);

        if (string.IsNullOrWhiteSpace(barcodeType) || !BarcodeTypes.IsValid(barcodeType.Trim()))
        {
            throw new DomainValidationException(
                "invalid_barcode_type",
                "Barcode type must be 'Manufacturer' or 'Internal'.");
        }

        var normalizedType = BarcodeTypes.Normalize(barcodeType);
        var defaultFmt = normalizedType == BarcodeTypes.Internal
            ? BarcodeFormats.Code128
            : DetectFormat(validBarcode);
        var normalizedFormat = BarcodeFormats.Normalize(format, defaultFmt);

        if (normalizedFormat == BarcodeFormats.Ean13 && !InternalBarcodeGenerator.IsValidEan13(validBarcode))
        {
            throw new DomainValidationException(
                "invalid_barcode_value",
                "EAN-13 barcode must be 13 digits with a valid check digit.");
        }

        return new ProductBarcode
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            Barcode = validBarcode,
            NormalizedBarcode = Normalize(validBarcode),
            BarcodeType = normalizedType,
            Format = normalizedFormat,
            IsPrimary = isPrimary,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow(),
            CreatedByUserId = createdByUserId
        };
    }

    public static ProductBarcode Rehydrate(
        Guid id,
        Guid tenantId,
        Guid productId,
        Guid productVariantId,
        string barcode,
        string barcodeType,
        string format,
        bool isPrimary,
        Guid? createdByUserId,
        DateTimeOffset createdAt,
        string? normalizedBarcode = null)
    {
        var validBarcode = ValidateAndTrimBarcode(barcode);
        var normalizedType = BarcodeTypes.Normalize(barcodeType);
        var normalizedFormat = BarcodeFormats.Normalize(format);
        var resolvedNormalized = string.IsNullOrWhiteSpace(normalizedBarcode)
            ? Normalize(validBarcode)
            : Normalize(normalizedBarcode);

        return new ProductBarcode
        {
            Id = id,
            TenantId = tenantId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            Barcode = validBarcode,
            NormalizedBarcode = resolvedNormalized,
            BarcodeType = normalizedType,
            Format = normalizedFormat,
            IsPrimary = isPrimary,
            CreatedByUserId = createdByUserId,
            CreatedAt = createdAt
        };
    }

    public void SetPrimary(bool isPrimary) => IsPrimary = isPrimary;

    public static string Normalize(string barcode) => (barcode ?? string.Empty).Trim().ToUpperInvariant();

    private static string ValidateAndTrimBarcode(string? barcode)
    {
        var trimmed = barcode?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length > 64)
        {
            throw new DomainValidationException(
                "invalid_barcode_value",
                "Barcode is required and must be 64 characters or fewer.");
        }

        foreach (var ch in trimmed)
        {
            if (char.IsControl(ch) || ch < 32 || ch > 126)
            {
                throw new DomainValidationException(
                    "invalid_barcode_value",
                    "Barcode must contain only printable ASCII characters.");
            }
        }

        return trimmed;
    }

    private static string DetectFormat(string barcode)
    {
        if (barcode.Length == 13 && barcode.All(char.IsAsciiDigit) && InternalBarcodeGenerator.IsValidEan13(barcode))
            return BarcodeFormats.Ean13;
        if (barcode.Length == 12 && barcode.All(char.IsAsciiDigit))
            return BarcodeFormats.UpcA;
        return BarcodeFormats.Code128;
    }
}
