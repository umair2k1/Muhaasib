using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Catalog.Barcodes;

public record ProductBarcodeDto(
    Guid Id,
    Guid ProductId,
    Guid ProductVariantId,
    string Barcode,
    string BarcodeType,
    string Format,
    bool IsPrimary,
    DateTimeOffset CreatedAt,
    string? ProductName = null,
    string? VariantName = null,
    string? Sku = null,
    string? Category = null,
    decimal? SellPrice = null,
    decimal? GstRate = null,
    string? HsnCode = null,
    decimal? Mrp = null,
    decimal? ExchangePrice = null,
    string? UnitOfMeasure = null,
    bool? AllowDecimalQty = null,
    string? SecondaryUnitOfMeasure = null,
    decimal? SecondaryToBaseFactor = null);

public record PosBarcodeLookupDto(
    Guid ProductId,
    Guid ProductVariantId,
    string ProductName,
    string VariantName,
    string Sku,
    string? Category,
    decimal SellPrice,
    decimal? WholesalePrice,
    decimal? MinimumSellingPrice,
    decimal GstRate,
    string? HsnCode,
    decimal StockQty,
    string StockStatus,
    string MatchedBarcode,
    string BarcodeType,
    string Format,
    decimal? Mrp = null,
    decimal? ExchangePrice = null,
    string? UnitOfMeasure = null,
    bool? AllowDecimalQty = null,
    string? SecondaryUnitOfMeasure = null,
    decimal? SecondaryToBaseFactor = null);

public record BarcodeLabelPdfDto(
    string ShopName,
    string ProductName,
    string VariantName,
    string Sku,
    decimal SellPrice,
    string Barcode,
    string Format,
    int Quantity);

public record BarcodeSettingsConfig(
    bool AllowDuplicateBarcodeAcrossVariants = false,
    string InternalBarcodePrefix = InternalBarcodeGenerator.DefaultPrefix,
    string InternalBarcodeFormat = BarcodeFormats.Code128,
    bool EnableSmartConsumerLookup = false);

public interface IBarcodeLabelPdfRenderer
{
    byte[] Render(BarcodeLabelPdfDto dto);
}

public static class BarcodeSettingsHelper
{
    public const string SettingKey = "barcode_settings";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public static async Task<BarcodeSettingsConfig> LoadAsync(
        IAppDbContext db,
        Guid tenantId,
        CancellationToken ct)
    {
        var query = from s in db.Set<Setting>().IgnoreQueryFilters().AsNoTracking()
                    join b in db.Set<Branch>().IgnoreQueryFilters().AsNoTracking() on s.BranchId equals b.Id into branchGroup
                    from b in branchGroup.DefaultIfEmpty()
                    where s.TenantId == tenantId && b == null && s.Key == SettingKey
                    select s.ValueJson;

        var rawJson = await query.FirstOrDefaultAsync(ct);

        if (string.IsNullOrWhiteSpace(rawJson))
            return new BarcodeSettingsConfig();

        try
        {
            var parsed = JsonSerializer.Deserialize<BarcodeSettingsConfig>(rawJson, JsonOptions);
            if (parsed is null)
                return new BarcodeSettingsConfig();

            return parsed with
            {
                InternalBarcodePrefix = InternalBarcodeGenerator.SanitizePrefix(parsed.InternalBarcodePrefix),
                InternalBarcodeFormat = string.Equals(parsed.InternalBarcodeFormat, BarcodeFormats.Ean13, StringComparison.OrdinalIgnoreCase)
                    ? BarcodeFormats.Ean13
                    : BarcodeFormats.Code128
            };
        }
        catch (JsonException)
        {
            return new BarcodeSettingsConfig();
        }
    }
}
