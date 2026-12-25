using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Inventory;

public class InventoryMovement
{
    public long Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BranchId { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid? ProductVariantId { get; private set; }
    public Guid? ImeiId { get; private set; }
    public string MovementType { get; private set; } = default!;
    public decimal QtyDelta { get; private set; }
    public decimal UnitCost { get; private set; }
    public string RefType { get; private set; } = default!;
    public string RefId { get; private set; } = default!;
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public string? DeviceId { get; private set; }
    public string? OperationId { get; private set; }

    private InventoryMovement() { }

    public static InventoryMovement Create(Guid tenantId, Guid branchId, Guid productId, Guid? imeiId,
        string movementType, decimal qtyDelta, decimal unitCost, string refType, string refId, Guid? createdBy,
        DateTimeOffset? createdAt = null, string? deviceId = null, string? operationId = null, Guid? productVariantId = null)
    {
        if (!Muhaasib.Domain.Inventory.MovementType.All.Contains(movementType))
            throw new DomainValidationException("invalid_movement_type", $"Unknown movement type '{movementType}'.");
        QuantityRules.EnsureValidPrecision(qtyDelta, "Quantity delta");
        if (qtyDelta == 0m)
            throw new DomainValidationException("invalid_qty_delta", "Quantity delta cannot be zero.");
        if (string.IsNullOrWhiteSpace(refType)) throw new ArgumentException("RefType is required.", nameof(refType));
        if (string.IsNullOrWhiteSpace(refId)) throw new ArgumentException("RefId is required.", nameof(refId));
        return new InventoryMovement
        {
            TenantId = tenantId,
            BranchId = branchId,
            ProductId = productId,
            ProductVariantId = productVariantId,
            ImeiId = imeiId,
            MovementType = movementType,
            QtyDelta = QuantityRules.NormalizeScale(qtyDelta),
            UnitCost = unitCost,
            RefType = refType,
            RefId = refId,
            CreatedBy = createdBy,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow(),
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId)
        };
    }

    public static InventoryMovement Rehydrate(
        long id, Guid tenantId, Guid branchId, Guid productId, Guid? imeiId,
        string movementType, decimal qtyDelta, decimal unitCost, string refType, string refId,
        DateTimeOffset createdAt, Guid? createdBy, string? deviceId = null, string? operationId = null)
    {
        return new InventoryMovement
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            ProductId = productId,
            ImeiId = imeiId,
            MovementType = movementType,
            QtyDelta = qtyDelta,
            UnitCost = unitCost,
            RefType = refType,
            RefId = refId,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
            DeviceId = Common.AttributionNormalizer.Normalize(deviceId),
            OperationId = Common.AttributionNormalizer.Normalize(operationId)
        };
    }
}
