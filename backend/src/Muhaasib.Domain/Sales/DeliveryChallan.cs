using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Sales;

public static class DeliveryChallanType
{
    public const string OnApproval = "OnApproval";
    public const string JobWork = "JobWork";
    public const string Transfer = "Transfer";
    public const string SupplyBeforeInvoice = "SupplyBeforeInvoice";
    public const string Other = "Other";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        OnApproval,
        JobWork,
        Transfer,
        SupplyBeforeInvoice,
        Other
    };

    public static string Normalize(string? value)
    {
        var trimmed = (value ?? string.Empty).Trim();
        foreach (var candidate in All)
        {
            if (string.Equals(candidate, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }

        throw new DomainValidationException(
            "invalid_delivery_challan_type",
            $"Unknown delivery challan type '{value}'. Must be one of: {string.Join(", ", All)}.");
    }
}

public static class DeliveryChallanStatus
{
    public const string Issued = "Issued";
    public const string Converted = "Converted";
    public const string Cancelled = "Cancelled";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Issued,
        Converted,
        Cancelled
    };
}

/// <summary>
/// Non-revenue GST Rule 55 delivery challan accompanying physical dispatch/movement of goods (§6.3).
/// </summary>
public class DeliveryChallan
{
    private readonly List<DeliveryChallanItem> _items = new();

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public string ChallanNumber { get; private set; } = default!;
    public DateOnly ChallanDate { get; private set; }
    public string ChallanType { get; private set; } = default!;
    public Guid? CustomerId { get; private set; }
    public string RecipientName { get; private set; } = default!;
    public string? RecipientGstin { get; private set; }
    public string? RecipientAddress { get; private set; }
    public string? PlaceOfSupplyStateCode { get; private set; }
    public string? VehicleNumber { get; private set; }
    public string? TransporterName { get; private set; }
    public string? Notes { get; private set; }
    public decimal TotalQty { get; private set; }
    public decimal DeclaredValue { get; private set; }
    public string Status { get; private set; } = DeliveryChallanStatus.Issued;
    public Guid? ConvertedSaleId { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }

    public IReadOnlyList<DeliveryChallanItem> Items => _items.AsReadOnly();

    private DeliveryChallan() { }

    public static DeliveryChallan Create(
        Guid tenantId,
        Guid branchId,
        string challanNumber,
        DateOnly challanDate,
        string challanType,
        Guid? customerId,
        string recipientName,
        string? recipientGstin,
        string? recipientAddress,
        string? placeOfSupplyStateCode,
        string? vehicleNumber,
        string? transporterName,
        string? notes,
        Guid createdBy,
        DateTimeOffset createdAt,
        string? deviceId = null,
        string? operationId = null)
    {
        if (string.IsNullOrWhiteSpace(challanNumber))
            throw new DomainValidationException("invalid_challan_number", "Delivery challan number is required.");
        if (string.IsNullOrWhiteSpace(recipientName))
            throw new DomainValidationException("challan_recipient_required", "Recipient name is required for a delivery challan.");

        return new DeliveryChallan
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = branchId,
            ChallanNumber = challanNumber.Trim(),
            ChallanDate = challanDate,
            ChallanType = DeliveryChallanType.Normalize(challanType),
            CustomerId = customerId,
            RecipientName = recipientName.Trim(),
            RecipientGstin = string.IsNullOrWhiteSpace(recipientGstin) ? null : recipientGstin.Trim().ToUpperInvariant(),
            RecipientAddress = string.IsNullOrWhiteSpace(recipientAddress) ? null : recipientAddress.Trim(),
            PlaceOfSupplyStateCode = placeOfSupplyStateCode,
            VehicleNumber = string.IsNullOrWhiteSpace(vehicleNumber) ? null : vehicleNumber.Trim().ToUpperInvariant(),
            TransporterName = string.IsNullOrWhiteSpace(transporterName) ? null : transporterName.Trim(),
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            TotalQty = 0,
            DeclaredValue = 0m,
            Status = DeliveryChallanStatus.Issued,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            DeviceId = AttributionNormalizer.Normalize(deviceId),
            OperationId = AttributionNormalizer.Normalize(operationId)
        };
    }

    public static DeliveryChallan Rehydrate(
        Guid id,
        Guid tenantId,
        Guid branchId,
        string challanNumber,
        DateOnly challanDate,
        string challanType,
        Guid? customerId,
        string recipientName,
        string? recipientGstin,
        string? recipientAddress,
        string? placeOfSupplyStateCode,
        string? vehicleNumber,
        string? transporterName,
        string? notes,
        decimal totalQty,
        decimal declaredValue,
        string status,
        Guid? convertedSaleId,
        Guid createdBy,
        DateTimeOffset createdAt,
        string? deviceId = null,
        string? operationId = null) => new()
    {
        Id = id,
        TenantId = tenantId,
        BranchId = branchId,
        ChallanNumber = challanNumber,
        ChallanDate = challanDate,
        ChallanType = challanType,
        CustomerId = customerId,
        RecipientName = recipientName,
        RecipientGstin = recipientGstin,
        RecipientAddress = recipientAddress,
        PlaceOfSupplyStateCode = placeOfSupplyStateCode,
        VehicleNumber = vehicleNumber,
        TransporterName = transporterName,
        Notes = notes,
        TotalQty = totalQty,
        DeclaredValue = declaredValue,
        Status = status,
        ConvertedSaleId = convertedSaleId,
        CreatedBy = createdBy,
        CreatedAt = createdAt,
        DeviceId = deviceId,
        OperationId = operationId
    };

    public void AddItem(DeliveryChallanItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _items.Add(item);
        TotalQty += item.Qty;
        DeclaredValue = Money.Round2(DeclaredValue + item.LineTotal);
    }

    public void MarkConverted(Guid saleId)
    {
        if (Status != DeliveryChallanStatus.Issued)
            throw new DomainValidationException("challan_not_issued", $"Cannot convert delivery challan with status '{Status}'.");
        Status = DeliveryChallanStatus.Converted;
        ConvertedSaleId = saleId;
    }

    public void Cancel(string? reason = null)
    {
        if (Status != DeliveryChallanStatus.Issued)
            throw new DomainValidationException("challan_not_issued", $"Cannot cancel delivery challan with status '{Status}'.");
        Status = DeliveryChallanStatus.Cancelled;
        if (!string.IsNullOrWhiteSpace(reason))
        {
            Notes = string.IsNullOrWhiteSpace(Notes)
                ? $"Cancelled: {reason.Trim()}"
                : $"{Notes}\nCancelled: {reason.Trim()}";
        }
    }
}

public class DeliveryChallanItem
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid DeliveryChallanId { get; private set; }
    public Guid? ProductId { get; private set; }
    public Guid? ProductVariantId { get; private set; }
    public string ItemName { get; private set; } = default!;
    public string? HsnSnapshot { get; private set; }
    public decimal Qty { get; private set; }
    public decimal UnitValue { get; private set; }
    public decimal LineTotal { get; private set; }
    public string? Imei { get; private set; }

    private DeliveryChallanItem() { }

    public static DeliveryChallanItem Create(
        Guid tenantId,
        Guid deliveryChallanId,
        Guid? productId,
        Guid? productVariantId,
        string itemName,
        string? hsnSnapshot,
        decimal qty,
        decimal unitValue,
        string? imei = null)
    {
        if (string.IsNullOrWhiteSpace(itemName))
            throw new DomainValidationException("invalid_item_name", "Item name is required.");
        if (qty <= 0)
            throw new DomainValidationException("invalid_qty", "Quantity must be greater than zero.");
        if (unitValue < 0m)
            throw new DomainValidationException("invalid_unit_value", "Declared unit value cannot be negative.");

        var roundedUnit = Money.Round2(unitValue);
        return new DeliveryChallanItem
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            DeliveryChallanId = deliveryChallanId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            ItemName = itemName.Trim(),
            HsnSnapshot = string.IsNullOrWhiteSpace(hsnSnapshot) ? null : hsnSnapshot.Trim(),
            Qty = qty,
            UnitValue = roundedUnit,
            LineTotal = Money.Round2(qty * roundedUnit),
            Imei = string.IsNullOrWhiteSpace(imei) ? null : imei.Trim()
        };
    }

    public static DeliveryChallanItem Rehydrate(
        Guid id,
        Guid tenantId,
        Guid deliveryChallanId,
        Guid? productId,
        Guid? productVariantId,
        string itemName,
        string? hsnSnapshot,
        decimal qty,
        decimal unitValue,
        decimal lineTotal,
        string? imei = null) => new()
    {
        Id = id,
        TenantId = tenantId,
        DeliveryChallanId = deliveryChallanId,
        ProductId = productId,
        ProductVariantId = productVariantId,
        ItemName = itemName,
        HsnSnapshot = hsnSnapshot,
        Qty = qty,
        UnitValue = unitValue,
        LineTotal = lineTotal,
        Imei = imei
    };
}
