using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Muhaasib.Application.Catalog.Barcodes;
using Muhaasib.Domain.Catalog;

namespace Muhaasib.Infrastructure.Catalog.BarcodeLookup;

/// <summary>
/// Opt-in GS1 India Smart Consumer product lookup provider.
/// Strictly disabled by default per tenant via <c>barcode_settings.enableSmartConsumerLookup</c>
/// and never required by the core barcode lookup workflow.
/// </summary>
public sealed class SmartConsumerProductProvider : IBarcodeLookupProvider
{
    public const string ProviderId = "SMART_CONSUMER";
    private const string EndpointBase = "https://smartconsumer.org.in/trace/product_detail";
    private const string DigitalLinkPrefix = "https://smartconsumer.org.in/01/";

    private readonly HttpClient _http;
    private readonly BarcodeLookupOptions _options;
    private readonly ILogger<SmartConsumerProductProvider> _logger;

    public SmartConsumerProductProvider(
        HttpClient http,
        IOptions<BarcodeLookupOptions> options,
        ILogger<SmartConsumerProductProvider> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;
    }

    public string ProviderName => ProviderId;
    public int Priority => 5;
    public bool IsEnabled => _options.AllowSmartConsumerFeatureFlag;
    public bool RequiresTenantOptIn => true;

    public async Task<ExternalBarcodeLookupResult> LookupAsync(string normalizedBarcode, CancellationToken ct)
    {
        if (!IsEnabled) return ExternalBarcodeLookupResult.NotFound();

        var digits = (normalizedBarcode ?? string.Empty).Trim();
        if (!InternalBarcodeGenerator.IsValidEan13(digits))
        {
            return ExternalBarcodeLookupResult.NotFound();
        }

        var gtin14 = string.Concat("0", digits);
        var digitalLink = $"{DigitalLinkPrefix}{gtin14}";
        var url = $"{EndpointBase}?scan_type=websc&url={Uri.EscapeDataString(digitalLink)}";

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("Accept", "application/json, */*");

            using var resp = await _http.SendAsync(req, ct);
            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                return ExternalBarcodeLookupResult.NotFound();
            }
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogWarning("Smart Consumer lookup returned HTTP {StatusCode}", (int)resp.StatusCode);
                return ExternalBarcodeLookupResult.TransientFailure();
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var hit = ParseResponse(doc.RootElement, gtin14, _logger);
            return hit is not null
                ? ExternalBarcodeLookupResult.Found(hit)
                : ExternalBarcodeLookupResult.NotFound();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Smart Consumer barcode lookup failed");
            return ExternalBarcodeLookupResult.TransientFailure();
        }
    }

    internal static ExternalBarcodeHit? ParseResponse(
        JsonElement root,
        string expectedGtin14,
        ILogger? logger = null)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (!root.TryGetProperty("status", out var statusProp) || statusProp.ValueKind != JsonValueKind.True)
            return null;
        if (!root.TryGetProperty("data", out var dataProp)
            || dataProp.ValueKind != JsonValueKind.Array
            || dataProp.GetArrayLength() == 0)
        {
            return null;
        }

        var item = dataProp[0];
        if (item.ValueKind != JsonValueKind.Object) return null;

        var returnedGtin = ReadString(item, "gtin");
        if (string.IsNullOrWhiteSpace(returnedGtin) || !GtinsMatch(returnedGtin, expectedGtin14))
        {
            logger?.LogWarning("Smart Consumer GTIN mismatch rejected");
            return null;
        }

        var name = ReadString(item, "name") ?? ReadString(item, "description");
        if (string.IsNullOrWhiteSpace(name)) return null;

        var manufacturer = item.TryGetProperty("company_detail", out var company)
            && company.ValueKind == JsonValueKind.Object
            ? ReadString(company, "name")
            : null;

        var hsnCode = NormalizeHsn(ReadString(item, "hs_code"));
        var gstRate = ResolveGstRate(item);
        var mrp = ResolveMrp(item);
        var quantityLabel = ResolveQuantityLabel(item);
        var isVerified = ReadBoolFlag(item, "verified");

        return new ExternalBarcodeHit(
            SourceProvider: ProviderId,
            ProductName: name,
            Brand: ReadString(item, "brand"),
            CategoryHint: ReadString(item, "category"),
            QuantityLabel: quantityLabel,
            SubCategory: ReadString(item, "sub_category"),
            Manufacturer: manufacturer,
            CountryOfOrigin: ReadString(item, "product_country"),
            HsnCode: hsnCode,
            GstRate: gstRate,
            Mrp: mrp,
            IsVerified: isVerified);
    }

    private static bool GtinsMatch(string returnedGtin, string expectedGtin14)
    {
        var returnedDigits = new string(returnedGtin.Where(char.IsAsciiDigit).ToArray());
        if (returnedDigits.Length is < 8 or > 14) return false;
        return string.Equals(returnedDigits.PadLeft(14, '0'), expectedGtin14, StringComparison.Ordinal);
    }

    private static decimal? ResolveGstRate(JsonElement item)
    {
        // Never add IGST + CGST + SGST together: prefer IGST, otherwise CGST + SGST.
        var igst = ReadDecimal(item, "igst");
        if (igst.HasValue && igst.Value >= 0m && igst.Value <= 100m)
            return decimal.Round(igst.Value, 2, MidpointRounding.AwayFromZero);

        var cgst = ReadDecimal(item, "cgst");
        var sgst = ReadDecimal(item, "sgst");
        if (cgst.HasValue && sgst.HasValue && cgst.Value >= 0m && sgst.Value >= 0m)
        {
            var combined = cgst.Value + sgst.Value;
            if (combined <= 100m)
                return decimal.Round(combined, 2, MidpointRounding.AwayFromZero);
        }

        return null;
    }

    private static decimal? ResolveMrp(JsonElement item)
    {
        if (!item.TryGetProperty("mrp", out var mrpProp)) return null;

        if (mrpProp.ValueKind == JsonValueKind.Array)
        {
            decimal? fallback = null;
            foreach (var entry in mrpProp.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object) continue;
                var amount = ReadDecimal(entry, "mrp");
                if (!amount.HasValue || amount.Value < 0m) continue;
                var currency = ReadString(entry, "currency");
                if (string.Equals(currency, "INR", StringComparison.OrdinalIgnoreCase))
                    return decimal.Round(amount.Value, 2, MidpointRounding.AwayFromZero);
                fallback ??= decimal.Round(amount.Value, 2, MidpointRounding.AwayFromZero);
            }
            return fallback;
        }

        var scalar = ReadDecimal(item, "mrp");
        return scalar.HasValue && scalar.Value >= 0m
            ? decimal.Round(scalar.Value, 2, MidpointRounding.AwayFromZero)
            : null;
    }

    private static string? ResolveQuantityLabel(JsonElement item)
    {
        if (!item.TryGetProperty("weights_and_measures", out var wam) || wam.ValueKind != JsonValueKind.Object)
            return null;

        var netContent = ReadString(wam, "net_content");
        if (!string.IsNullOrWhiteSpace(netContent)) return netContent;

        var netWeight = ReadString(wam, "net_weight");
        if (string.IsNullOrWhiteSpace(netWeight)) return null;

        var unit = ReadString(wam, "measurement_unit");
        return string.IsNullOrWhiteSpace(unit) ? netWeight : $"{netWeight} {unit}";
    }

    private static string? NormalizeHsn(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var digits = new string(raw.Where(char.IsAsciiDigit).ToArray());
        return digits.Length is >= 2 and <= 16 ? digits : null;
    }

    private static string? ReadString(JsonElement obj, string propName)
    {
        if (!obj.TryGetProperty(propName, out var prop)) return null;
        var s = prop.ValueKind switch
        {
            JsonValueKind.String => prop.GetString(),
            JsonValueKind.Number => prop.GetRawText(),
            _ => null
        };
        var trimmed = s?.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }

    private static decimal? ReadDecimal(JsonElement obj, string propName)
    {
        var raw = ReadString(obj, propName);
        if (raw is null) return null;
        return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    private static bool? ReadBoolFlag(JsonElement obj, string propName)
    {
        if (!obj.TryGetProperty(propName, out var prop)) return null;
        return prop.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number when prop.TryGetInt32(out var n) => n == 1 ? true : n == 0 ? false : null,
            JsonValueKind.String => prop.GetString()?.Trim() switch
            {
                "1" or "true" or "TRUE" => true,
                "0" or "false" or "FALSE" => false,
                _ => null
            },
            _ => null
        };
    }
}
