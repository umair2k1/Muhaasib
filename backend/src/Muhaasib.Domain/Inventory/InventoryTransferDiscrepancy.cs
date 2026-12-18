using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Inventory;

public static class TransferDiscrepancyType
{
    public const string Damaged = "Damaged";
    public const string Shortage = "Shortage";

    public static readonly IReadOnlyList<string> All = new[] { Damaged, Shortage };
}

public class InventoryTransferDiscrepancy
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid TransferId { get; private set; }
    public Guid? TransferReceiptId { get; private set; }
    public Guid FromBranchId { get; private set; }
    public Guid ToBranchId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid? ProductVariantId { get; private set; }
    public string DiscrepancyType { get; private set; } = default!;
    public int Qty { get; private set; }
    public decimal UnitCost { get; private set; }
    public string Reason { get; private set; } = default!;
    public Guid RecordedBy { get; private set; }
    public DateTimeOffset RecordedAt { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }

    private InventoryTransferDiscrepancy() { }

    public static InventoryTransferDiscrepancy Create(
        Guid tenantId,
        Guid transferId,
        Guid? transferReceiptId,
        Guid fromBranchId,
        Guid toBranchId,
        Guid productId,
        Guid? productVariantId,
        string discrepancyType,
        int qty,
        decimal unitCost,
        string reason,
        Guid recordedBy,
        DateTimeOffset? recordedAt = null,
        string? deviceId = null,
        string? operationId = null)
    {
        if (!TransferDiscrepancyType.All.Contains(discrepancyType))
            throw new DomainValidationException("invalid_discrepancy_type", $"Unknown discrepancy type '{discrepancyType}'.");
        if (qty <= 0)
            throw new DomainValidationException("invalid_quantity", "Discrepancy quantity must be positive.");
        if (unitCost < 0m)
            throw new DomainValidationException("invalid_cost", "Discrepancy unit cost cannot be negative.");
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainValidationException("discrepancy_reason_required", "A reason is required for transfer discrepancies.");

        return new InventoryTransferDiscrepancy
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            TransferId = transferId,
            TransferReceiptId = transferReceiptId,
            FromBranchId = fromBranchId,
            ToBranchId = toBranchId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            DiscrepancyType = discrepancyType,
            Qty = qty,
            UnitCost = Common.Money.Round2(unitCost),
            Reason = reason.Trim(),
            RecordedBy = recordedBy,
            RecordedAt = recordedAt ?? TimeProvider.System.GetUtcNow(),
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId)
        };
    }

    public static InventoryTransferDiscrepancy Rehydrate(
        Guid id,
        Guid tenantId,
        Guid transferId,
        Guid? transferReceiptId,
        Guid fromBranchId,
        Guid toBranchId,
        Guid productId,
        Guid? productVariantId,
        string discrepancyType,
        int qty,
        decimal unitCost,
        string reason,
        Guid recordedBy,
        DateTimeOffset recordedAt,
        string? deviceId = null,
        string? operationId = null)
    {
        return new InventoryTransferDiscrepancy
        {
            Id = id,
            TenantId = tenantId,
            TransferId = transferId,
            TransferReceiptId = transferReceiptId,
            FromBranchId = fromBranchId,
            ToBranchId = toBranchId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            DiscrepancyType = discrepancyType,
            Qty = qty,
            UnitCost = Common.Money.Round2(unitCost),
            Reason = reason,
            RecordedBy = recordedBy,
            RecordedAt = recordedAt,
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId)
        };
    }
}
