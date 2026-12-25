using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Inventory;

public class InventoryTransferReceipt
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid TransferId { get; private set; }
    public Guid BranchId { get; private set; }
    public decimal ReceivedQty { get; private set; }
    public decimal DamagedQty { get; private set; }
    public decimal ShortQty { get; private set; }
    public string? Notes { get; private set; }
    public Guid ReceivedBy { get; private set; }
    public DateTimeOffset ReceivedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }

    private InventoryTransferReceipt() { }

    public static InventoryTransferReceipt Create(
        Guid tenantId,
        Guid transferId,
        Guid branchId,
        decimal receivedQty,
        decimal damagedQty,
        decimal shortQty,
        string? notes,
        Guid receivedBy,
        DateTimeOffset? receivedAt = null,
        string? deviceId = null,
        string? operationId = null)
    {
        QuantityRules.EnsureNonNegative(receivedQty, "Received quantity");
        QuantityRules.EnsureNonNegative(damagedQty, "Damaged quantity");
        QuantityRules.EnsureNonNegative(shortQty, "Short quantity");
        if (receivedQty + damagedQty + shortQty <= 0m)
            throw new DomainValidationException("invalid_quantity", "Receipt must process at least one unit.");

        return new InventoryTransferReceipt
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            TransferId = transferId,
            BranchId = branchId,
            ReceivedQty = receivedQty,
            DamagedQty = damagedQty,
            ShortQty = shortQty,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            ReceivedBy = receivedBy,
            ReceivedAt = receivedAt ?? TimeProvider.System.GetUtcNow(),
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId)
        };
    }

    public static InventoryTransferReceipt Rehydrate(
        Guid id,
        Guid tenantId,
        Guid transferId,
        Guid branchId,
        decimal receivedQty,
        decimal damagedQty,
        decimal shortQty,
        string? notes,
        Guid receivedBy,
        DateTimeOffset receivedAt,
        string? deviceId = null,
        string? operationId = null)
    {
        return new InventoryTransferReceipt
        {
            Id = id,
            TenantId = tenantId,
            TransferId = transferId,
            BranchId = branchId,
            ReceivedQty = receivedQty,
            DamagedQty = damagedQty,
            ShortQty = shortQty,
            Notes = notes,
            ReceivedBy = receivedBy,
            ReceivedAt = receivedAt,
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId)
        };
    }
}
