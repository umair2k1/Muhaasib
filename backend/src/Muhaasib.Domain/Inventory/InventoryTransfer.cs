using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Inventory;

public static class TransferStatus
{
    public const string Draft = "Draft";
    public const string Pending = "Pending";
    public const string PartiallyReceived = "PartiallyReceived";
    public const string Received = "Received";
    public const string ClosedWithDiscrepancy = "ClosedWithDiscrepancy";

    public static readonly IReadOnlyList<string> All = new[]
    {
        Draft,
        Pending,
        PartiallyReceived,
        Received,
        ClosedWithDiscrepancy
    };

    public static bool IsValid(string status) =>
        All.Contains(status);

    public static bool IsInTransit(string status) =>
        status is Pending or PartiallyReceived;
}

public class InventoryTransfer
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid FromBranchId { get; private set; }
    public Guid ToBranchId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid? ProductVariantId { get; private set; }
    public decimal Qty { get; private set; }
    public decimal ReceivedQty { get; private set; }
    public decimal DamagedQty { get; private set; }
    public decimal ShortQty { get; private set; }
    public decimal RemainingInTransitQty => Status == TransferStatus.Draft ? 0m : QuantityRules.NormalizeScale(Qty - ReceivedQty - DamagedQty - ShortQty);
    public decimal UnitCost { get; private set; }
    public string Status { get; private set; } = default!;
    public Guid[]? ImeiIds { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? DispatchedBy { get; private set; }
    public DateTimeOffset? DispatchedAt { get; private set; }
    public Guid? ReceivedBy { get; private set; }
    public DateTimeOffset? ReceivedAt { get; private set; }
    public Guid? ClosedBy { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public string? CloseReason { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public string? ReceivedDeviceId { get; private set; }
    public string? ReceivedOperationId { get; private set; }

    private InventoryTransfer() { }

    public static InventoryTransfer CreateDraft(Guid tenantId, Guid fromBranchId, Guid toBranchId,
        Guid productId, decimal qty, Guid[]? imeiIds, Guid createdBy, DateTimeOffset? createdAt = null,
        string? deviceId = null, string? operationId = null, Guid? productVariantId = null, decimal unitCost = 0m)
    {
        ValidateCreateArgs(fromBranchId, toBranchId, qty, unitCost);

        var now = createdAt ?? TimeProvider.System.GetUtcNow();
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
            Status = TransferStatus.Draft,
            ImeiIds = imeiIds,
            CreatedBy = createdBy,
            CreatedAt = now,
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId)
        };
    }

    public static InventoryTransfer CreatePending(Guid tenantId, Guid fromBranchId, Guid toBranchId,
        Guid productId, decimal qty, Guid[]? imeiIds, Guid createdBy, DateTimeOffset? createdAt = null,
        string? deviceId = null, string? operationId = null, Guid? productVariantId = null, decimal unitCost = 0m)
    {
        ValidateCreateArgs(fromBranchId, toBranchId, qty, unitCost);

        var now = createdAt ?? TimeProvider.System.GetUtcNow();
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
            CreatedAt = now,
            DispatchedBy = createdBy,
            DispatchedAt = now,
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId)
        };
    }

    private static void ValidateCreateArgs(Guid fromBranchId, Guid toBranchId, decimal qty, decimal unitCost)
    {
        if (fromBranchId == toBranchId)
            throw new DomainValidationException("invalid_transfer_destination", "Cannot transfer to the same branch.");
        QuantityRules.EnsurePositive(qty, "Transfer quantity");
        if (unitCost < 0m)
            throw new DomainValidationException("invalid_cost", "Transfer unit cost cannot be negative.");
    }

    public static InventoryTransfer Rehydrate(
        Guid id,
        Guid tenantId,
        Guid fromBranchId,
        Guid toBranchId,
        Guid productId,
        decimal qty,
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
        decimal unitCost = 0m,
        decimal receivedQty = 0m,
        decimal damagedQty = 0m,
        decimal shortQty = 0m,
        Guid? dispatchedBy = null,
        DateTimeOffset? dispatchedAt = null,
        Guid? closedBy = null,
        DateTimeOffset? closedAt = null,
        string? closeReason = null)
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
            ReceivedQty = receivedQty,
            DamagedQty = damagedQty,
            ShortQty = shortQty,
            UnitCost = Common.Money.Round2(unitCost),
            Status = status,
            ImeiIds = imeiIds,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            DispatchedBy = dispatchedBy,
            DispatchedAt = dispatchedAt,
            ReceivedBy = receivedBy,
            ReceivedAt = receivedAt,
            ClosedBy = closedBy,
            ClosedAt = closedAt,
            CloseReason = closeReason,
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId),
            ReceivedDeviceId = Common.AttributionNormalizer.Normalize(receivedDeviceId),
            ReceivedOperationId = Common.AttributionNormalizer.Normalize(receivedOperationId)
        };
    }

    public void Dispatch(Guid dispatchedBy, DateTimeOffset? dispatchedAt = null, decimal? unitCost = null)
    {
        if (Status != TransferStatus.Draft)
            throw new DomainValidationException("transfer_not_draft", "Only draft transfers can be dispatched.");
        if (unitCost.HasValue)
        {
            if (unitCost.Value < 0m)
                throw new DomainValidationException("invalid_cost", "Transfer unit cost cannot be negative.");
            UnitCost = Common.Money.Round2(unitCost.Value);
        }

        Status = TransferStatus.Pending;
        DispatchedBy = dispatchedBy;
        DispatchedAt = dispatchedAt ?? TimeProvider.System.GetUtcNow();
    }

    public void RecordReceipt(
        decimal receivedQty,
        decimal damagedQty,
        decimal shortQty,
        Guid receivedBy,
        DateTimeOffset? receivedAt = null,
        string? receivedDeviceId = null,
        string? receivedOperationId = null,
        string? closeReason = null)
    {
        if (Status == TransferStatus.Draft)
            throw new DomainValidationException("transfer_not_dispatched", "Transfer must be dispatched before it can be received.");
        if (!TransferStatus.IsInTransit(Status))
            throw new DomainValidationException("transfer_already_received", "Transfer has already been received or closed.");

        QuantityRules.EnsureNonNegative(receivedQty, "Received quantity");
        QuantityRules.EnsureNonNegative(damagedQty, "Damaged quantity");
        QuantityRules.EnsureNonNegative(shortQty, "Short quantity");

        decimal totalProcessed = receivedQty + damagedQty + shortQty;
        if (totalProcessed <= 0m)
            throw new DomainValidationException("invalid_quantity", "At least one receipt, damage, or shortage quantity must be positive.");

        if (totalProcessed > RemainingInTransitQty)
            throw new DomainValidationException("transfer_receipt_exceeds_remaining",
                $"Cannot process {QuantityRules.Format(totalProcessed)} units; only {QuantityRules.Format(RemainingInTransitQty)} units remain in transit.");

        var now = receivedAt ?? TimeProvider.System.GetUtcNow();
        ReceivedQty = QuantityRules.NormalizeScale(ReceivedQty + receivedQty);
        DamagedQty = QuantityRules.NormalizeScale(DamagedQty + damagedQty);
        ShortQty = QuantityRules.NormalizeScale(ShortQty + shortQty);
        ReceivedBy = receivedBy;
        ReceivedAt = now;
        ReceivedDeviceId = Common.AttributionNormalizer.Normalize(receivedDeviceId);
        ReceivedOperationId = Common.AttributionNormalizer.Normalize(receivedOperationId);

        if (RemainingInTransitQty == 0m)
        {
            if (DamagedQty > 0m || ShortQty > 0m)
            {
                Status = TransferStatus.ClosedWithDiscrepancy;
                ClosedBy = receivedBy;
                ClosedAt = now;
                if (!string.IsNullOrWhiteSpace(closeReason))
                {
                    CloseReason = closeReason.Trim();
                }
            }
            else
            {
                Status = TransferStatus.Received;
            }
        }
        else
        {
            Status = TransferStatus.PartiallyReceived;
        }
    }

    public decimal CloseWithDiscrepancy(
        Guid closedBy,
        string reason,
        DateTimeOffset? closedAt = null,
        string? receivedDeviceId = null,
        string? receivedOperationId = null)
    {
        if (Status == TransferStatus.Draft)
            throw new DomainValidationException("transfer_not_dispatched", "Draft transfer cannot be closed with discrepancy.");
        if (!TransferStatus.IsInTransit(Status) || RemainingInTransitQty <= 0m)
            throw new DomainValidationException("transfer_already_received", "Transfer has no remaining in-transit quantity to close.");
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainValidationException("discrepancy_reason_required", "A reason is required to close remaining in-transit stock as a discrepancy.");

        var shortQty = RemainingInTransitQty;
        var now = closedAt ?? TimeProvider.System.GetUtcNow();

        ShortQty = QuantityRules.NormalizeScale(ShortQty + shortQty);
        Status = TransferStatus.ClosedWithDiscrepancy;
        ClosedBy = closedBy;
        ClosedAt = now;
        CloseReason = reason.Trim();
        ReceivedDeviceId = Common.AttributionNormalizer.Normalize(receivedDeviceId);
        ReceivedOperationId = Common.AttributionNormalizer.Normalize(receivedOperationId);

        return shortQty;
    }

    public void MarkReceived(Guid receivedBy, DateTimeOffset? receivedAt = null,
        string? receivedDeviceId = null, string? receivedOperationId = null)
    {
        RecordReceipt(RemainingInTransitQty, 0, 0, receivedBy, receivedAt, receivedDeviceId, receivedOperationId);
    }
}
