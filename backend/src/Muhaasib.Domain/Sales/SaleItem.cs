using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Common;

namespace Muhaasib.Domain.Sales;

public class SaleItem
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid SaleId { get; private set; }
    public Guid? ProductId { get; private set; }
    public Guid? ProductVariantId { get; private set; }
    public string PriceTier { get; private set; } = Catalog.PriceTier.Retail;
    public string ItemName { get; private set; } = default!;
    public string Category { get; private set; } = default!;
    public decimal Qty { get; private set; }
    public string UnitOfMeasureSnapshot { get; private set; } = UnitOfMeasure.Pcs;
    public decimal? EnteredQty { get; private set; }
    public string? EnteredUnit { get; private set; }
    public decimal PricePerUnit { get; private set; }
    public decimal ListPricePerUnit { get; private set; }
    public decimal DiscountAmount { get; private set; }
    public decimal DiscountPercent { get; private set; }
    public decimal? PurchasePriceSnapshot { get; private set; }
    public string? HsnSnapshot { get; private set; }
    public bool IsGift { get; private set; }
    public decimal Taxable { get; private set; }
    public decimal Cgst { get; private set; }
    public decimal Sgst { get; private set; }
    public decimal Igst { get; private set; }
    public decimal GstRateSnapshot { get; private set; }
    public string? Imei { get; private set; }
    public string SerialStatus { get; private set; } = SerialRegistrationStatus.NotRequired;
    public bool IsSavingsSpecialPriceApplied { get; private set; }
    public decimal? SavingsSpecialPriceSnapshot { get; private set; }

    private SaleItem() { }

    public static SaleItem Create(
        Guid tenantId,
        Guid saleId,
        Guid? productId,
        string itemName,
        string category,
        decimal qty,
        decimal pricePerUnit,
        decimal? purchasePriceSnapshot,
        string? hsnSnapshot,
        bool isGift,
        decimal taxable,
        decimal cgst,
        decimal sgst,
        string? imei,
        Guid? productVariantId = null,
        string? priceTier = null,
        string? serialStatus = null,
        decimal? listPricePerUnit = null,
        decimal discountAmount = 0m,
        decimal discountPercent = 0m,
        bool isSavingsSpecialPriceApplied = false,
        decimal? savingsSpecialPriceSnapshot = null,
        string? unitOfMeasureSnapshot = null,
        decimal? enteredQty = null,
        string? enteredUnit = null,
        decimal igst = 0m,
        decimal gstRateSnapshot = 0m)
    {
        QuantityRules.EnsurePositive(qty);
        if (enteredQty.HasValue)
        {
            QuantityRules.EnsurePositive(enteredQty.Value, "Entered quantity");
        }

        return new SaleItem
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            SaleId = saleId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            PriceTier = Catalog.PriceTier.Normalize(priceTier),
            ItemName = itemName,
            Category = category,
            Qty = QuantityRules.NormalizeScale(qty),
            UnitOfMeasureSnapshot = UnitOfMeasure.Normalize(unitOfMeasureSnapshot),
            EnteredQty = enteredQty.HasValue ? QuantityRules.NormalizeScale(enteredQty.Value) : null,
            EnteredUnit = UnitOfMeasure.NormalizeOptional(enteredUnit),
            PricePerUnit = pricePerUnit,
            ListPricePerUnit = listPricePerUnit ?? pricePerUnit,
            DiscountAmount = discountAmount,
            DiscountPercent = discountPercent,
            PurchasePriceSnapshot = purchasePriceSnapshot,
            HsnSnapshot = hsnSnapshot,
            IsGift = isGift,
            Taxable = taxable,
            Cgst = cgst,
            Sgst = sgst,
            Igst = igst,
            GstRateSnapshot = gstRateSnapshot,
            Imei = imei,
            SerialStatus = string.IsNullOrWhiteSpace(serialStatus)
                ? (string.IsNullOrWhiteSpace(imei) ? SerialRegistrationStatus.NotRequired : SerialRegistrationStatus.Registered)
                : serialStatus,
            IsSavingsSpecialPriceApplied = isSavingsSpecialPriceApplied,
            SavingsSpecialPriceSnapshot = savingsSpecialPriceSnapshot
        };
    }

    public static SaleItem Rehydrate(
        Guid id, Guid tenantId, Guid saleId, Guid? productId, string itemName, string category,
        decimal qty, decimal pricePerUnit, decimal? purchasePriceSnapshot, string? hsnSnapshot,
        bool isGift, decimal taxable, decimal cgst, decimal sgst, string? imei,
        Guid? productVariantId = null, string? priceTier = null, string? serialStatus = null,
        decimal? listPricePerUnit = null, decimal discountAmount = 0m, decimal discountPercent = 0m,
        bool isSavingsSpecialPriceApplied = false, decimal? savingsSpecialPriceSnapshot = null,
        string? unitOfMeasureSnapshot = null, decimal? enteredQty = null, string? enteredUnit = null,
        decimal igst = 0m, decimal gstRateSnapshot = 0m)
    {
        return new SaleItem
        {
            Id = id,
            TenantId = tenantId,
            SaleId = saleId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            PriceTier = string.IsNullOrWhiteSpace(priceTier) ? Catalog.PriceTier.Retail : priceTier,
            ItemName = itemName,
            Category = category,
            Qty = qty,
            UnitOfMeasureSnapshot = string.IsNullOrWhiteSpace(unitOfMeasureSnapshot) ? UnitOfMeasure.Pcs : unitOfMeasureSnapshot,
            EnteredQty = enteredQty,
            EnteredUnit = enteredUnit,
            PricePerUnit = pricePerUnit,
            ListPricePerUnit = listPricePerUnit ?? pricePerUnit,
            DiscountAmount = discountAmount,
            DiscountPercent = discountPercent,
            PurchasePriceSnapshot = purchasePriceSnapshot,
            HsnSnapshot = hsnSnapshot,
            IsGift = isGift,
            Taxable = taxable,
            Cgst = cgst,
            Sgst = sgst,
            Igst = igst,
            GstRateSnapshot = gstRateSnapshot,
            Imei = imei,
            SerialStatus = string.IsNullOrWhiteSpace(serialStatus)
                ? (string.IsNullOrWhiteSpace(imei) ? SerialRegistrationStatus.NotRequired : SerialRegistrationStatus.Registered)
                : serialStatus,
            IsSavingsSpecialPriceApplied = isSavingsSpecialPriceApplied,
            SavingsSpecialPriceSnapshot = savingsSpecialPriceSnapshot
        };
    }

    public void AttachSerial(string serialNumber, bool allUnitsRegistered)
    {
        if (Qty == 1m)
        {
            Imei = serialNumber.Trim();
        }
        else
        {
            var trimmed = serialNumber.Trim();
            Imei = string.IsNullOrWhiteSpace(Imei) ? trimmed : $"{Imei}, {trimmed}";
        }

        if (allUnitsRegistered)
        {
            SerialStatus = SerialRegistrationStatus.Registered;
        }
    }

    public void MarkSerialVoided() => SerialStatus = SerialRegistrationStatus.Voided;
}
