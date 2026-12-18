using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Domain.Tests.Inventory;

public class InventoryTransferTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid WarehouseId = Guid.NewGuid();
    private static readonly Guid ShopId = Guid.NewGuid();
    private static readonly Guid ProductId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();

    [Fact]
    public void DraftTransfer_CanBeDispatched_AndPartiallyReceived_AndClosedWithDiscrepancy()
    {
        var transfer = InventoryTransfer.CreateDraft(
            TenantId, WarehouseId, ShopId, ProductId, 10, null, UserId, unitCost: 500m);

        Assert.Equal(TransferStatus.Draft, transfer.Status);
        Assert.Equal(0, transfer.RemainingInTransitQty);

        var receiveBeforeDispatch = Assert.Throws<DomainValidationException>(() =>
            transfer.RecordReceipt(5, 0, 0, UserId));
        Assert.Equal("transfer_not_dispatched", receiveBeforeDispatch.Code);

        transfer.Dispatch(UserId);
        Assert.Equal(TransferStatus.Pending, transfer.Status);
        Assert.Equal(10, transfer.RemainingInTransitQty);

        transfer.RecordReceipt(6, 2, 0, UserId);
        Assert.Equal(TransferStatus.PartiallyReceived, transfer.Status);
        Assert.Equal(6, transfer.ReceivedQty);
        Assert.Equal(2, transfer.DamagedQty);
        Assert.Equal(2, transfer.RemainingInTransitQty);

        var overReceive = Assert.Throws<DomainValidationException>(() =>
            transfer.RecordReceipt(3, 0, 0, UserId));
        Assert.Equal("transfer_receipt_exceeds_remaining", overReceive.Code);

        var closedShort = transfer.CloseWithDiscrepancy(UserId, "2 units lost in transit");
        Assert.Equal(2, closedShort);
        Assert.Equal(TransferStatus.ClosedWithDiscrepancy, transfer.Status);
        Assert.Equal(2, transfer.ShortQty);
        Assert.Equal(0, transfer.RemainingInTransitQty);
        Assert.Equal("2 units lost in transit", transfer.CloseReason);
    }

    [Fact]
    public void CloseWithDiscrepancy_WithoutReason_Throws()
    {
        var transfer = InventoryTransfer.CreatePending(
            TenantId, WarehouseId, ShopId, ProductId, 5, null, UserId);

        var ex = Assert.Throws<DomainValidationException>(() =>
            transfer.CloseWithDiscrepancy(UserId, "   "));
        Assert.Equal("discrepancy_reason_required", ex.Code);
    }

    [Fact]
    public void TransferDiscrepancy_RequiresPositiveQtyAndReason()
    {
        var transferId = Guid.NewGuid();
        var ex = Assert.Throws<DomainValidationException>(() =>
            InventoryTransferDiscrepancy.Create(
                TenantId, transferId, null, WarehouseId, ShopId, ProductId, null,
                TransferDiscrepancyType.Damaged, 2, 500m, "", UserId));
        Assert.Equal("discrepancy_reason_required", ex.Code);

        var record = InventoryTransferDiscrepancy.Create(
            TenantId, transferId, null, WarehouseId, ShopId, ProductId, null,
            TransferDiscrepancyType.Damaged, 2, 500m, "Crushed box", UserId);
        Assert.Equal(2, record.Qty);
        Assert.Equal(500m, record.UnitCost);
        Assert.Equal("Crushed box", record.Reason);
    }
}
