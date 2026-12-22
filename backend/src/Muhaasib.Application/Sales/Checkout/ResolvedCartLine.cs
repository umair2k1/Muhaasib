namespace Muhaasib.Application.Sales.Checkout;

public record ResolvedSerialUnit(string SerialNumber, Guid ImeiRowId);

public record ResolvedCartLine(
    Guid ProductId,
    string ProductName,
    string Category,
    int Qty,
    decimal PricePerUnit,
    decimal? PurchasePriceSnapshot,
    string? HsnCode,
    decimal GstRate,
    bool IsGift,
    string? Imei,
    Guid? ImeiRowId,
    decimal LineTaxable,
    decimal LineCgst,
    decimal LineSgst,
    Guid? ProductVariantId = null,
    string PriceTier = "Retail",
    decimal StandardPricePerUnit = 0m,
    decimal? MinimumSellingPrice = null,
    bool IsSerialized = false,
    int? WarrantyMonths = null,
    bool RequiresSerialForWarranty = true,
    IReadOnlyList<ResolvedSerialUnit>? SerialUnits = null,
    decimal ListPricePerUnit = 0m,
    decimal DiscountAmount = 0m,
    decimal DiscountPercent = 0m,
    decimal NetLineTotal = 0m,
    bool IsSavingsSpecialPriceApplied = false,
    decimal? SavingsSpecialPriceSnapshot = null,
    decimal? OverridePricePerUnit = null);
