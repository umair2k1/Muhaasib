using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Suppliers;

/// <summary>
/// Immutable append-only GST debit note linked to a supplier purchase return (§6.3, §9.3).
/// </summary>
public class DebitNote
{
    private readonly List<DebitNoteItem> _items = new();

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public string DebitNoteNumber { get; private set; } = default!;
    public DateOnly DebitNoteDate { get; private set; }
    public Guid SupplierReturnId { get; private set; }
    public Guid? PurchaseId { get; private set; }
    public string? SupplierInvoiceNumber { get; private set; }
    public Guid SupplierId { get; private set; }
    public string SupplierName { get; private set; } = default!;
    public string? SupplierGstin { get; private set; }
    public string? SupplierPhone { get; private set; }
    public string? SupplierAddress { get; private set; }
    public string? PlaceOfSupplyStateCode { get; private set; }
    public bool IsInterState { get; private set; }
    public string SettlementType { get; private set; } = default!;
    public string? Reason { get; private set; }
    public string? Notes { get; private set; }
    public decimal TotalQty { get; private set; }
    public decimal TotalTaxable { get; private set; }
    public decimal TotalCgst { get; private set; }
    public decimal TotalSgst { get; private set; }
    public decimal TotalIgst { get; private set; }
    public decimal GrandTotal { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }

    public IReadOnlyList<DebitNoteItem> Items => _items.AsReadOnly();

    private DebitNote() { }

    public static DebitNote Create(
        Guid tenantId,
        Guid branchId,
        string debitNoteNumber,
        DateOnly debitNoteDate,
        Guid supplierReturnId,
        Guid? purchaseId,
        string? supplierInvoiceNumber,
        Guid supplierId,
        string supplierName,
        string? supplierGstin,
        string? supplierPhone,
        string? supplierAddress,
        string? placeOfSupplyStateCode,
        bool isInterState,
        string settlementType,
        string? reason,
        string? notes,
        decimal totalQty,
        decimal totalTaxable,
        decimal totalCgst,
        decimal totalSgst,
        decimal totalIgst,
        decimal grandTotal,
        Guid createdBy,
        DateTimeOffset createdAt,
        string? deviceId = null,
        string? operationId = null)
    {
        if (string.IsNullOrWhiteSpace(debitNoteNumber))
            throw new DomainValidationException("invalid_debit_note_number", "Debit note number is required.");
        if (!Suppliers.SettlementType.IsValid(settlementType))
            throw new DomainValidationException("invalid_settlement_type", $"Unknown settlement type '{settlementType}'.");
        if (totalQty <= 0 || grandTotal <= 0m || totalTaxable < 0m || totalCgst < 0m || totalSgst < 0m || totalIgst < 0m)
            throw new DomainValidationException("invalid_debit_note_amount", "Debit note quantities and grand total must be positive and tax components non-negative.");

        return new DebitNote
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = branchId,
            DebitNoteNumber = debitNoteNumber.Trim(),
            DebitNoteDate = debitNoteDate,
            SupplierReturnId = supplierReturnId,
            PurchaseId = purchaseId,
            SupplierInvoiceNumber = string.IsNullOrWhiteSpace(supplierInvoiceNumber) ? null : supplierInvoiceNumber.Trim(),
            SupplierId = supplierId,
            SupplierName = string.IsNullOrWhiteSpace(supplierName) ? throw new DomainValidationException("invalid_supplier_name", "Supplier name is required.") : supplierName.Trim(),
            SupplierGstin = string.IsNullOrWhiteSpace(supplierGstin) ? null : supplierGstin.Trim().ToUpperInvariant(),
            SupplierPhone = supplierPhone,
            SupplierAddress = supplierAddress,
            PlaceOfSupplyStateCode = placeOfSupplyStateCode,
            IsInterState = isInterState,
            SettlementType = settlementType,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            TotalQty = totalQty,
            TotalTaxable = Money.Round2(totalTaxable),
            TotalCgst = Money.Round2(totalCgst),
            TotalSgst = Money.Round2(totalSgst),
            TotalIgst = Money.Round2(totalIgst),
            GrandTotal = Money.Round2(grandTotal),
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId)
        };
    }

    public static DebitNote Rehydrate(
        Guid id,
        Guid tenantId,
        Guid branchId,
        string debitNoteNumber,
        DateOnly debitNoteDate,
        Guid supplierReturnId,
        Guid? purchaseId,
        string? supplierInvoiceNumber,
        Guid supplierId,
        string supplierName,
        string? supplierGstin,
        string? supplierPhone,
        string? supplierAddress,
        string? placeOfSupplyStateCode,
        bool isInterState,
        string settlementType,
        string? reason,
        string? notes,
        decimal totalQty,
        decimal totalTaxable,
        decimal totalCgst,
        decimal totalSgst,
        decimal totalIgst,
        decimal grandTotal,
        Guid createdBy,
        DateTimeOffset createdAt,
        string? deviceId = null,
        string? operationId = null) => new()
    {
        Id = id,
        TenantId = tenantId,
        BranchId = branchId,
        DebitNoteNumber = debitNoteNumber,
        DebitNoteDate = debitNoteDate,
        SupplierReturnId = supplierReturnId,
        PurchaseId = purchaseId,
        SupplierInvoiceNumber = supplierInvoiceNumber,
        SupplierId = supplierId,
        SupplierName = supplierName,
        SupplierGstin = supplierGstin,
        SupplierPhone = supplierPhone,
        SupplierAddress = supplierAddress,
        PlaceOfSupplyStateCode = placeOfSupplyStateCode,
        IsInterState = isInterState,
        SettlementType = settlementType,
        Reason = reason,
        Notes = notes,
        TotalQty = totalQty,
        TotalTaxable = totalTaxable,
        TotalCgst = totalCgst,
        TotalSgst = totalSgst,
        TotalIgst = totalIgst,
        GrandTotal = grandTotal,
        CreatedBy = createdBy,
        CreatedAt = createdAt,
        DeviceId = deviceId,
        OperationId = operationId
    };

    public void AddItem(DebitNoteItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _items.Add(item);
    }
}

public class DebitNoteItem
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid DebitNoteId { get; private set; }
    public Guid SupplierReturnItemId { get; private set; }
    public Guid? ProductId { get; private set; }
    public string ItemName { get; private set; } = default!;
    public string? HsnSnapshot { get; private set; }
    public decimal GstRate { get; private set; }
    public decimal Qty { get; private set; }
    public decimal ReturnRate { get; private set; }
    public decimal Taxable { get; private set; }
    public decimal Cgst { get; private set; }
    public decimal Sgst { get; private set; }
    public decimal Igst { get; private set; }
    public decimal LineTotal { get; private set; }
    public string[]? ImeiNumbers { get; private set; }

    private DebitNoteItem() { }

    public static DebitNoteItem Create(
        Guid tenantId,
        Guid debitNoteId,
        Guid supplierReturnItemId,
        Guid? productId,
        string itemName,
        string? hsnSnapshot,
        decimal gstRate,
        decimal qty,
        decimal returnRate,
        decimal taxable,
        decimal cgst,
        decimal sgst,
        decimal igst,
        decimal lineTotal,
        string[]? imeiNumbers = null)
    {
        if (string.IsNullOrWhiteSpace(itemName))
            throw new DomainValidationException("invalid_item_name", "Item name is required.");
        if (qty <= 0)
            throw new DomainValidationException("invalid_qty", "Debit note line quantity must be greater than zero.");
        if (returnRate < 0m || gstRate < 0m || taxable < 0m || cgst < 0m || sgst < 0m || igst < 0m || lineTotal < 0m)
            throw new DomainValidationException("invalid_debit_note_amount", "Debit note line amounts and GST rate cannot be negative.");

        return new DebitNoteItem
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            DebitNoteId = debitNoteId,
            SupplierReturnItemId = supplierReturnItemId,
            ProductId = productId,
            ItemName = itemName.Trim(),
            HsnSnapshot = string.IsNullOrWhiteSpace(hsnSnapshot) ? null : hsnSnapshot.Trim(),
            GstRate = gstRate,
            Qty = qty,
            ReturnRate = Money.Round2(returnRate),
            Taxable = Money.Round2(taxable),
            Cgst = Money.Round2(cgst),
            Sgst = Money.Round2(sgst),
            Igst = Money.Round2(igst),
            LineTotal = Money.Round2(lineTotal),
            ImeiNumbers = imeiNumbers
        };
    }

    public static DebitNoteItem Rehydrate(
        Guid id,
        Guid tenantId,
        Guid debitNoteId,
        Guid supplierReturnItemId,
        Guid? productId,
        string itemName,
        string? hsnSnapshot,
        decimal gstRate,
        decimal qty,
        decimal returnRate,
        decimal taxable,
        decimal cgst,
        decimal sgst,
        decimal igst,
        decimal lineTotal,
        string[]? imeiNumbers = null) => new()
    {
        Id = id,
        TenantId = tenantId,
        DebitNoteId = debitNoteId,
        SupplierReturnItemId = supplierReturnItemId,
        ProductId = productId,
        ItemName = itemName,
        HsnSnapshot = hsnSnapshot,
        GstRate = gstRate,
        Qty = qty,
        ReturnRate = returnRate,
        Taxable = taxable,
        Cgst = cgst,
        Sgst = sgst,
        Igst = igst,
        LineTotal = lineTotal,
        ImeiNumbers = imeiNumbers
    };
}
