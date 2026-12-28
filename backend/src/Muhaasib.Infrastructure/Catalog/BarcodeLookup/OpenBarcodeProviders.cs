using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Muhaasib.Application.Catalog.Barcodes;

namespace Muhaasib.Infrastructure.Catalog.BarcodeLookup;

public abstract class OpenFactsBarcodeProviderBase : IBarcodeLookupProvider
{
    private readonly HttpClient _http;
    private readonly BarcodeLookupOptions _options;
    private readonly ILogger _logger;

    protected OpenFactsBarcodeProviderBase(
        HttpClient http,
        IOptions<BarcodeLookupOptions> options,
        ILogger logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;
    }

    public abstract string ProviderName { get; }
    public abstract int Priority { get; }
    protected abstract string BaseUrl { get; }
    public bool IsEnabled => _options.EnableOpenFactsProviders;

    public async Task<ExternalBarcodeLookupResult> LookupAsync(string normalizedBarcode, CancellationToken ct)
    {
        if (!IsEnabled) return ExternalBarcodeLookupResult.NotFound();
        try
        {
            var url = $"{BaseUrl}/api/v2/product/{Uri.EscapeDataString(normalizedBarcode)}.json?fields=product_name,product_name_en,brands,categories,quantity";
            using var resp = await _http.GetAsync(url, ct);
            if (resp.StatusCode == HttpStatusCode.NotFound) return ExternalBarcodeLookupResult.NotFound();
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogWarning("External barcode lookup provider {Provider} returned HTTP {StatusCode}", ProviderName, (int)resp.StatusCode);
                return ExternalBarcodeLookupResult.TransientFailure();
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = doc.RootElement;
            if (root.TryGetProperty("status", out var statusProp) && statusProp.ValueKind == JsonValueKind.Number && statusProp.GetInt32() == 0)
                return ExternalBarcodeLookupResult.NotFound();
            if (!root.TryGetProperty("product", out var prod) || prod.ValueKind != JsonValueKind.Object)
                return ExternalBarcodeLookupResult.NotFound();

            var name = ReadString(prod, "product_name") ?? ReadString(prod, "product_name_en");
            if (string.IsNullOrWhiteSpace(name)) return ExternalBarcodeLookupResult.NotFound();

            return ExternalBarcodeLookupResult.Found(new ExternalBarcodeHit(
                SourceProvider: ProviderName,
                ProductName: name,
                Brand: ReadString(prod, "brands"),
                CategoryHint: ReadString(prod, "categories"),
                QuantityLabel: ReadString(prod, "quantity")));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "External barcode lookup failed for provider {Provider}", ProviderName);
            return ExternalBarcodeLookupResult.TransientFailure();
        }
    }

    private static string? ReadString(JsonElement obj, string propName)
    {
        if (!obj.TryGetProperty(propName, out var prop) || prop.ValueKind != JsonValueKind.String)
            return null;
        var s = prop.GetString()?.Trim();
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }
}

public sealed class OpenProductsFactsProvider : OpenFactsBarcodeProviderBase
{
    public OpenProductsFactsProvider(HttpClient http, IOptions<BarcodeLookupOptions> options, ILogger<OpenProductsFactsProvider> logger)
        : base(http, options, logger) { }

    public override string ProviderName => "OPEN_PRODUCTS_FACTS";
    public override int Priority => 10;
    protected override string BaseUrl => "https://world.openproductsfacts.org";
}

public sealed class OpenFoodFactsProvider : OpenFactsBarcodeProviderBase
{
    public OpenFoodFactsProvider(HttpClient http, IOptions<BarcodeLookupOptions> options, ILogger<OpenFoodFactsProvider> logger)
        : base(http, options, logger) { }

    public override string ProviderName => "OPEN_FOOD_FACTS";
    public override int Priority => 20;
    protected override string BaseUrl => "https://world.openfoodfacts.org";
}

public sealed class OpenBeautyFactsProvider : OpenFactsBarcodeProviderBase
{
    public OpenBeautyFactsProvider(HttpClient http, IOptions<BarcodeLookupOptions> options, ILogger<OpenBeautyFactsProvider> logger)
        : base(http, options, logger) { }

    public override string ProviderName => "OPEN_BEAUTY_FACTS";
    public override int Priority => 30;
    protected override string BaseUrl => "https://world.openbeautyfacts.org";
}

public sealed class UpcItemDbProvider : IBarcodeLookupProvider
{
    private readonly HttpClient _http;
    private readonly BarcodeLookupOptions _options;
    private readonly ILogger<UpcItemDbProvider> _logger;

    public UpcItemDbProvider(HttpClient http, IOptions<BarcodeLookupOptions> options, ILogger<UpcItemDbProvider> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;
    }

    public string ProviderName => "UPCITEMDB";
    public int Priority => 40;
    public bool IsEnabled => _options.EnableUpcItemDbTrial || !string.IsNullOrWhiteSpace(_options.UpcItemDbUserKey);

    public async Task<ExternalBarcodeLookupResult> LookupAsync(string normalizedBarcode, CancellationToken ct)
    {
        if (!IsEnabled) return ExternalBarcodeLookupResult.NotFound();
        try
        {
            var hasKey = !string.IsNullOrWhiteSpace(_options.UpcItemDbUserKey);
            var endpoint = hasKey
                ? $"https://api.upcitemdb.com/prod/v1/lookup?upc={Uri.EscapeDataString(normalizedBarcode)}"
                : $"https://api.upcitemdb.com/prod/trial/lookup?upc={Uri.EscapeDataString(normalizedBarcode)}";

            using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
            if (hasKey)
            {
                req.Headers.TryAddWithoutValidation("user_key", _options.UpcItemDbUserKey);
                if (!string.IsNullOrWhiteSpace(_options.UpcItemDbKeyType))
                    req.Headers.TryAddWithoutValidation("key_type", _options.UpcItemDbKeyType);
            }

            using var resp = await _http.SendAsync(req, ct);
            if (resp.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
                return ExternalBarcodeLookupResult.NotFound();
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogWarning("External barcode lookup provider {Provider} returned HTTP {StatusCode}", ProviderName, (int)resp.StatusCode);
                return ExternalBarcodeLookupResult.TransientFailure();
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("items", out var items)
                || items.ValueKind != JsonValueKind.Array
                || items.GetArrayLength() == 0)
            {
                return ExternalBarcodeLookupResult.NotFound();
            }

            var first = items[0];
            var title = first.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()?.Trim() : null;
            if (string.IsNullOrWhiteSpace(title)) return ExternalBarcodeLookupResult.NotFound();

            var brand = first.TryGetProperty("brand", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString()?.Trim() : null;
            var category = first.TryGetProperty("category", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()?.Trim() : null;
            return ExternalBarcodeLookupResult.Found(new ExternalBarcodeHit(ProviderName, title, brand, category));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "External barcode lookup failed for provider {Provider}", ProviderName);
            return ExternalBarcodeLookupResult.TransientFailure();
        }
    }
}
