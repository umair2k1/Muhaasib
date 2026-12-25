namespace Muhaasib.Infrastructure.Printing;

public record InvoicePdfLineDto(
    string ItemName,
    string? Hsn,
    decimal Qty,
    decimal PricePerUnit,
    decimal Taxable,
    decimal Cgst,
    decimal Sgst,
    string? Imei,
    bool IsGift,
    string? Category = null,
    string UnitOfMeasure = "pcs",
    decimal? EnteredQty = null,
    string? EnteredUnit = null,
    decimal Igst = 0m,
    decimal GstRate = 0m
);

public record InvoicePdfDto(
    string ShopName,
    string? ShopAddress,
    string? ShopPhone,
    string? ShopEmail,
    string? ShopGstin,
    string InvoiceNumber,
    string InvoiceType,
    DateTimeOffset SaleDate,
    string CustomerName,
    string? CustomerGstin,
    IReadOnlyList<InvoicePdfLineDto> Lines,
    decimal TotalTaxable,
    decimal TotalCgst,
    decimal TotalSgst,
    decimal Discount,
    decimal GrandTotal,
    decimal AmountPaid,
    decimal Balance,
    string? PaymentMode,
    string? Description,
    string? IrnDisplay,
    string? IrnQrDataUrl, // both null until Phase 8 (roadmap) e-invoicing activates; slots reserved now
    byte[]? LogoBytes = null,
    string? CustomerPhone = null,
    decimal TotalIgst = 0m,
    string? PlaceOfSupplyStateCode = null
);
