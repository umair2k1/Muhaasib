using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Inventory;

public static class TransferStatus
{
    public const string Pending = "Pending";
    public const string Received = "Received";
}

public class InventoryTransfer
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid FromBranchId { get; private set; }
    public Guid ToBranchId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid? ProductVariantId { get; private set; }
    public int Qty { get; private set; }
    public decimal UnitCost { get; private set; }
    public string Status { get; private set; } = default!;
    public Guid[]? ImeiIds { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? ReceivedBy { get; private set; }
    public DateTimeOffset? ReceivedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public string? ReceivedDeviceId { get; private set; }
    public string? ReceivedOperationId { get; private set; }

    private InventoryTransfer() { }

    public static InventoryTransfer CreatePending(Guid tenantId, Guid fromBranchId, Guid toBranchId,
        Guid productId, int qty, Guid[]? imeiIds, Guid createdBy, DateTimeOffset? createdAt = null,
        string? deviceId = null, string? operationId = null, Guid? productVariantId = null, decimal unitCost = 0m)
    {
        if (fromBranchId == toBranchId)
            throw new DomainValidationException("invalid_transfer_destination", "Cannot transfer to the same branch.");
        if (qty <= 0)
            throw new DomainValidationException("invalid_quantity", "Transfer quantity must be positive.");
        if (unitCost < 0m)
            throw new DomainValidationException("invalid_cost", "Transfer unit cost cannot be negative.");

        return new InventoryTransfer
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            FromBranchId = fromBranchId,
            ToBranchId = toBranchId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            Qty = qty,
            UnitCost = Common.Money.Round2(unitCost),
            Status = TransferStatus.Pending,
            ImeiIds = imeiIds,
            CreatedBy = createdBy,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow(),
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId)
        };
    }

    public static InventoryTransfer Rehydrate(
        Guid id,
        Guid tenantId,
        Guid fromBranchId,
        Guid toBranchId,
        Guid productId,
        int qty,
        string status,
        Guid[]? imeiIds,
        Guid createdBy,
        DateTimeOffset createdAt,
        Guid? receivedBy,
        DateTimeOffset? receivedAt,
        string? deviceId = null,
        string? operationId = null,
        string? receivedDeviceId = null,
        string? receivedOperationId = null,
        Guid? productVariantId = null,
        decimal unitCost = 0m)
    {
        return new InventoryTransfer
        {
            Id = id,
            TenantId = tenantId,
            FromBranchId = fromBranchId,
            ToBranchId = toBranchId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            Qty = qty,
            UnitCost = Common.Money.Round2(unitCost),
            Status = status,
            ImeiIds = imeiIds,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            ReceivedBy = receivedBy,
            ReceivedAt = receivedAt,
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId),
            ReceivedDeviceId = Common.AttributionNormalizer.Normalize(receivedDeviceId),
            ReceivedOperationId = Common.AttributionNormalizer.Normalize(receivedOperationId)
        };
    }

    public void MarkReceived(Guid receivedBy, DateTimeOffset? receivedAt = null,
        string? receivedDeviceId = null, string? receivedOperationId = null)
    {
        if (Status == TransferStatus.Received)
            throw new DomainValidationException("transfer_already_received", "Transfer has already been received.");

        Status = TransferStatus.Received;
        ReceivedBy = receivedBy;
        ReceivedAt = receivedAt ?? TimeProvider.System.GetUtcNow();
        ReceivedDeviceId = Common.AttributionNormalizer.Normalize(receivedDeviceId);
        ReceivedOperationId = Common.AttributionNormalizer.Normalize(receivedOperationId);
    }
}
