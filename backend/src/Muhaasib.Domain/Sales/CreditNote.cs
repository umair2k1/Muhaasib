using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Sales;

/// <summary>
/// Immutable append-only GST credit note issued for sales returns, exchanges, or owner-approved no-bill returns (§6.3, §6.5).
/// </summary>
public class CreditNote
{
    public const int MaxReasonLength = 500;
    public const int MaxEvidenceLength = 1000;

    private readonly List<CreditNoteItem> _items = new();

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public string CreditNoteNumber { get; private set; } = default!;
    public DateOnly CreditNoteDate { get; private set; }
    public Guid? OriginalSaleId { get; private set; }
    public string? OriginalInvoiceNumber { get; private set; }
    public Guid? SaleExchangeId { get; private set; }
    public Guid? CustomerId { get; private set; }
    public string CustomerName { get; private set; } = default!;
    public string? CustomerGstin { get; private set; }
    public string? PlaceOfSupplyStateCode { get; private set; }
    public bool IsInterState { get; private set; }
    public bool IsNoBillReturn { get; private set; }
    public Guid? NoBillApprovalRequestId { get; private set; }
    public string? EvidenceNotes { get; private set; }
    public string Reason { get; private set; } = default!;
    public decimal TotalTaxable { get; private set; }
    public decimal TotalCgst { get; private set; }
    public decimal TotalSgst { get; private set; }
    public decimal TotalIgst { get; private set; }
    public decimal GrandTotal { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }

    public IReadOnlyList<CreditNoteItem> Items => _items.AsReadOnly();

    private CreditNote() { }

    public static CreditNote Create(
        Guid tenantId,
        Guid branchId,
        string creditNoteNumber,
        DateOnly creditNoteDate,
        Guid? originalSaleId,
        string? originalInvoiceNumber,
        Guid? saleExchangeId,
        Guid? customerId,
        string? customerName,
        string? customerGstin,
        string? placeOfSupplyStateCode,
        bool isInterState,
        bool isNoBillReturn,
        Guid? noBillApprovalRequestId,
        string? evidenceNotes,
        string reason,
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
        if (string.IsNullOrWhiteSpace(creditNoteNumber))
            throw new DomainValidationException("invalid_credit_note_number", "Credit note number is required.");
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainValidationException("credit_note_reason_required", "A reason is required for a credit note.");

        var trimmedReason = reason.Trim();
        if (trimmedReason.Length > MaxReasonLength)
            throw new DomainValidationException("credit_note_reason_too_long", $"Credit note reason must be {MaxReasonLength} characters or fewer.");

        string? normalizedEvidence = null;
        if (!string.IsNullOrWhiteSpace(evidenceNotes))
        {
            normalizedEvidence = evidenceNotes.Trim();
            if (normalizedEvidence.Length > MaxEvidenceLength)
                throw new DomainValidationException("credit_note_evidence_too_long", $"Evidence notes must be {MaxEvidenceLength} characters or fewer.");
        }

        if (isNoBillReturn)
        {
            if (originalSaleId.HasValue)
                throw new DomainValidationException("no_bill_return_cannot_link_sale", "A no-bill return credit note cannot link to an original sale.");
            if (!noBillApprovalRequestId.HasValue || noBillApprovalRequestId.Value == Guid.Empty)
                throw new DomainValidationException("no_bill_return_approval_required", "Owner approval is required for a return without an original bill.");
            if (string.IsNullOrWhiteSpace(normalizedEvidence))
                throw new DomainValidationException("no_bill_return_evidence_required", "Evidence details are required for a return without an original bill.");
        }
        else if (!originalSaleId.HasValue)
        {
            throw new DomainValidationException("credit_note_original_sale_required", "Original sale ID is required unless this is an approved no-bill return.");
        }

        if (totalTaxable < 0m || totalCgst < 0m || totalSgst < 0m || totalIgst < 0m || grandTotal <= 0m)
            throw new DomainValidationException("invalid_credit_note_amount", "Credit note tax components cannot be negative and grand total must be positive.");

        return new CreditNote
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = branchId,
            CreditNoteNumber = creditNoteNumber.Trim(),
            CreditNoteDate = creditNoteDate,
            OriginalSaleId = originalSaleId,
            OriginalInvoiceNumber = string.IsNullOrWhiteSpace(originalInvoiceNumber) ? null : originalInvoiceNumber.Trim(),
            SaleExchangeId = saleExchangeId,
            CustomerId = customerId,
            CustomerName = string.IsNullOrWhiteSpace(customerName) ? "Walk-in Customer" : customerName.Trim(),
            CustomerGstin = string.IsNullOrWhiteSpace(customerGstin) ? null : customerGstin.Trim().ToUpperInvariant(),
            PlaceOfSupplyStateCode = placeOfSupplyStateCode,
            IsInterState = isInterState,
            IsNoBillReturn = isNoBillReturn,
            NoBillApprovalRequestId = noBillApprovalRequestId,
            EvidenceNotes = normalizedEvidence,
            Reason = trimmedReason,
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

    public static CreditNote Rehydrate(
        Guid id,
        Guid tenantId,
        Guid branchId,
        string creditNoteNumber,
        DateOnly creditNoteDate,
        Guid? originalSaleId,
        string? originalInvoiceNumber,
        Guid? saleExchangeId,
        Guid? customerId,
        string customerName,
        string? customerGstin,
        string? placeOfSupplyStateCode,
        bool isInterState,
        bool isNoBillReturn,
        Guid? noBillApprovalRequestId,
        string? evidenceNotes,
        string reason,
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
        CreditNoteNumber = creditNoteNumber,
        CreditNoteDate = creditNoteDate,
        OriginalSaleId = originalSaleId,
        OriginalInvoiceNumber = originalInvoiceNumber,
        SaleExchangeId = saleExchangeId,
        CustomerId = customerId,
        CustomerName = customerName,
        CustomerGstin = customerGstin,
        PlaceOfSupplyStateCode = placeOfSupplyStateCode,
        IsInterState = isInterState,
        IsNoBillReturn = isNoBillReturn,
        NoBillApprovalRequestId = noBillApprovalRequestId,
        EvidenceNotes = evidenceNotes,
        Reason = reason,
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

    public void AddItem(CreditNoteItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _items.Add(item);
    }
}

public class CreditNoteItem
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid CreditNoteId { get; private set; }
    public Guid? OriginalSaleItemId { get; private set; }
    public Guid? ProductId { get; private set; }
    public Guid? ProductVariantId { get; private set; }
    public string ItemName { get; private set; } = default!;
    public string Category { get; private set; } = default!;
    public string? HsnSnapshot { get; private set; }
    public decimal GstRate { get; private set; }
    public decimal Qty { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal Taxable { get; private set; }
    public decimal Cgst { get; private set; }
    public decimal Sgst { get; private set; }
    public decimal Igst { get; private set; }
    public decimal LineTotal { get; private set; }
    public bool IsDamaged { get; private set; }
    public string? Imei { get; private set; }

    private CreditNoteItem() { }

    public static CreditNoteItem Create(
        Guid tenantId,
        Guid creditNoteId,
        Guid? originalSaleItemId,
        Guid? productId,
        Guid? productVariantId,
        string itemName,
        string category,
        string? hsnSnapshot,
        decimal gstRate,
        decimal qty,
        decimal unitPrice,
        decimal taxable,
        decimal cgst,
        decimal sgst,
        decimal igst,
        decimal lineTotal,
        bool isDamaged,
        string? imei = null)
    {
        if (string.IsNullOrWhiteSpace(itemName))
            throw new DomainValidationException("invalid_item_name", "Item name is required.");
        if (qty <= 0)
            throw new DomainValidationException("invalid_return_qty", "Credit note item quantity must be greater than zero.");
        if (unitPrice < 0m || gstRate < 0m || taxable < 0m || cgst < 0m || sgst < 0m || igst < 0m || lineTotal < 0m)
            throw new DomainValidationException("invalid_credit_note_amount", "Credit note line amounts and GST rate cannot be negative.");

        return new CreditNoteItem
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            CreditNoteId = creditNoteId,
            OriginalSaleItemId = originalSaleItemId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            ItemName = itemName.Trim(),
            Category = string.IsNullOrWhiteSpace(category) ? "General" : category.Trim(),
            HsnSnapshot = string.IsNullOrWhiteSpace(hsnSnapshot) ? null : hsnSnapshot.Trim(),
            GstRate = gstRate,
            Qty = qty,
            UnitPrice = Money.Round2(unitPrice),
            Taxable = Money.Round2(taxable),
            Cgst = Money.Round2(cgst),
            Sgst = Money.Round2(sgst),
            Igst = Money.Round2(igst),
            LineTotal = Money.Round2(lineTotal),
            IsDamaged = isDamaged,
            Imei = string.IsNullOrWhiteSpace(imei) ? null : imei.Trim()
        };
    }

    public static CreditNoteItem Rehydrate(
        Guid id,
        Guid tenantId,
        Guid creditNoteId,
        Guid? originalSaleItemId,
        Guid? productId,
        Guid? productVariantId,
        string itemName,
        string category,
        string? hsnSnapshot,
        decimal gstRate,
        decimal qty,
        decimal unitPrice,
        decimal taxable,
        decimal cgst,
        decimal sgst,
        decimal igst,
        decimal lineTotal,
        bool isDamaged,
        string? imei = null) => new()
    {
        Id = id,
        TenantId = tenantId,
        CreditNoteId = creditNoteId,
        OriginalSaleItemId = originalSaleItemId,
        ProductId = productId,
        ProductVariantId = productVariantId,
        ItemName = itemName,
        Category = category,
        HsnSnapshot = hsnSnapshot,
        GstRate = gstRate,
        Qty = qty,
        UnitPrice = unitPrice,
        Taxable = taxable,
        Cgst = cgst,
        Sgst = sgst,
        Igst = igst,
        LineTotal = lineTotal,
        IsDamaged = isDamaged,
        Imei = imei
    };
}
