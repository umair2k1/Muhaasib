using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Suppliers;

public class SupplierReturn
{
    private readonly List<SupplierReturnItem> _items = new();

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public string ReturnNumber { get; private set; } = default!;
    public DateOnly ReturnDate { get; private set; }
    public Guid SupplierId { get; private set; }
    public string? SupplierPhone { get; private set; }
    public string? SupplierAddress { get; private set; }
    public decimal TotalQty { get; private set; }
    public decimal TotalAmount { get; private set; }
    public string SettlementType { get; private set; } = default!;
    public string? Reason { get; private set; }
    public string? Notes { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }

    public IReadOnlyList<SupplierReturnItem> Items => _items.AsReadOnly();

    private SupplierReturn() { }

    public static SupplierReturn Create(
        Guid tenantId,
        Guid branchId,
        string returnNumber,
        DateOnly returnDate,
        Guid supplierId,
        string? supplierPhone,
        string? supplierAddress,
        string settlementType,
        string? reason,
        string? notes,
        Guid createdBy,
        DateTimeOffset? createdAt = null,
        string? deviceId = null,
        string? operationId = null)
    {
        if (string.IsNullOrWhiteSpace(returnNumber))
            throw new DomainValidationException("invalid_return_number", "Return number is required.");

        if (!Suppliers.SettlementType.IsValid(settlementType))
            throw new DomainValidationException("invalid_settlement_type", $"Unknown settlement type '{settlementType}'.");

        return new SupplierReturn
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BranchId = branchId,
            ReturnNumber = returnNumber,
            ReturnDate = returnDate,
            SupplierId = supplierId,
            SupplierPhone = supplierPhone,
            SupplierAddress = supplierAddress,
            TotalQty = 0,
            TotalAmount = 0m,
            SettlementType = settlementType,
            Reason = reason,
            Notes = notes,
            CreatedBy = createdBy,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow(),
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId)
        };
    }

    public static SupplierReturn Rehydrate(
        Guid id, Guid tenantId, Guid branchId, string returnNumber, DateOnly returnDate,
        Guid supplierId, string? supplierPhone, string? supplierAddress, decimal totalQty,
        decimal totalAmount, string settlementType, string? reason, string? notes,
        Guid createdBy, DateTimeOffset createdAt,
        string? deviceId = null, string? operationId = null)
    {
        return new SupplierReturn
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            ReturnNumber = returnNumber,
            ReturnDate = returnDate,
            SupplierId = supplierId,
            SupplierPhone = supplierPhone,
            SupplierAddress = supplierAddress,
            TotalQty = totalQty,
            TotalAmount = totalAmount,
            SettlementType = settlementType,
            Reason = reason,
            Notes = notes,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId)
        };
    }

    public void AddItem(SupplierReturnItem item)
    {
        if (item == null) throw new ArgumentNullException(nameof(item));
        _items.Add(item);
        TotalQty = QuantityRules.NormalizeScale(TotalQty + item.Qty);
        TotalAmount += item.LineTotal;
    }

    public void SetTotals(decimal totalQty, decimal totalAmount)
    {
        TotalQty = QuantityRules.NormalizeScale(totalQty);
        TotalAmount = totalAmount;
    }

    public SupplierReturnItem AddItem(
        Guid? productId,
        string itemName,
        decimal qty,
        decimal purchasePrice,
        decimal returnRate,
        string[]? imeiNumbers = null)
    {
        var item = SupplierReturnItem.Create(
            TenantId,
            Id,
            productId,
            itemName,
            qty,
            purchasePrice,
            returnRate,
            imeiNumbers);

        AddItem(item);
        return item;
    }
}
