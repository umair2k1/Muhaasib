using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;
using Xunit;

namespace Muhaasib.Domain.Tests.Inventory;

public class PendingStockDiscrepancyTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid BranchId = Guid.NewGuid();
    private static readonly Guid SaleId = Guid.NewGuid();
    private static readonly Guid SaleItemId = Guid.NewGuid();
    private static readonly Guid ProductId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid ResolverId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_ZeroStockSale_ComputesShortageAndAttribution()
    {
        var discrepancy = PendingStockDiscrepancy.Create(
            TenantId, BranchId, SaleId, SaleItemId, "SHP1-2627-00001",
            ProductId, null, requestedQty: 3, availableQtyBeforeSale: 0,
            unitCost: 125.456m, isOfflineSync: true, UserId, Now,
            deviceId: " device-01 ", operationId: " op-123 ");

        Assert.Equal(StockDiscrepancyStatus.Pending, discrepancy.Status);
        Assert.Equal(3, discrepancy.RequestedQty);
        Assert.Equal(0, discrepancy.AvailableQtyBeforeSale);
        Assert.Equal(3, discrepancy.ShortageQty);
        Assert.Equal(125.46m, discrepancy.UnitCost);
        Assert.True(discrepancy.IsOfflineSync);
        Assert.Equal("device-01", discrepancy.DeviceId);
        Assert.Equal("op-123", discrepancy.OperationId);
        Assert.Null(discrepancy.ResolvedAt);
        Assert.Null(discrepancy.ResolvedBy);
    }

    [Fact]
    public void Create_PartialStockSale_ComputesExactShortage()
    {
        var discrepancy = PendingStockDiscrepancy.Create(
            TenantId, BranchId, SaleId, SaleItemId, "SHP1-2627-00002",
            ProductId, null, requestedQty: 5, availableQtyBeforeSale: 2,
            unitCost: 50m, isOfflineSync: false, UserId, Now);

        Assert.Equal(3, discrepancy.ShortageQty);
        Assert.False(discrepancy.IsOfflineSync);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1, 0)]
    [InlineData(2, -1)]
    [InlineData(2, 2)]
    [InlineData(2, 3)]
    public void Create_InvalidQuantities_Throws(int requested, int available)
    {
        Assert.Throws<DomainValidationException>(() =>
            PendingStockDiscrepancy.Create(
                TenantId, BranchId, SaleId, SaleItemId, "INV-1",
                ProductId, null, requested, available, 10m, false, UserId, Now));
    }

    [Fact]
    public void Resolve_WithStockAdjustment_RecordsWhoWhenWhyAndAdjustment()
    {
        var discrepancy = PendingStockDiscrepancy.Create(
            TenantId, BranchId, SaleId, SaleItemId, "INV-1",
            ProductId, null, 2, 0, 10m, false, UserId, Now);

        var resolvedAt = Now.AddMinutes(30);
        discrepancy.Resolve(
            ResolverId,
            resolvedAt,
            StockDiscrepancyResolutionType.StockAdjustment,
            " Found 2 units on back shelf ",
            adjustmentQty: 2,
            adjustmentReferenceId: discrepancy.Id.ToString());

        Assert.Equal(StockDiscrepancyStatus.Resolved, discrepancy.Status);
        Assert.Equal(ResolverId, discrepancy.ResolvedBy);
        Assert.Equal(resolvedAt, discrepancy.ResolvedAt);
        Assert.Equal(StockDiscrepancyResolutionType.StockAdjustment, discrepancy.ResolutionType);
        Assert.Equal("Found 2 units on back shelf", discrepancy.ResolutionNotes);
        Assert.Equal(2, discrepancy.AdjustmentQty);
        Assert.Equal(discrepancy.Id.ToString(), discrepancy.AdjustmentReferenceId);
    }

    [Fact]
    public void Resolve_AlreadyResolved_Throws()
    {
        var discrepancy = PendingStockDiscrepancy.Create(
            TenantId, BranchId, SaleId, SaleItemId, "INV-1",
            ProductId, null, 1, 0, 10m, false, UserId, Now);
        discrepancy.Resolve(ResolverId, Now.AddMinutes(5), StockDiscrepancyResolutionType.DocumentedResolution, "Count verified");

        var ex = Assert.Throws<DomainValidationException>(() =>
            discrepancy.Resolve(ResolverId, Now.AddMinutes(10), StockDiscrepancyResolutionType.DocumentedResolution, "Second attempt"));

        Assert.Equal("discrepancy_already_resolved", ex.Code);
    }

    [Fact]
    public void Resolve_StockAdjustmentWithoutQtyOrRef_Throws()
    {
        var discrepancy = PendingStockDiscrepancy.Create(
            TenantId, BranchId, SaleId, SaleItemId, "INV-1",
            ProductId, null, 1, 0, 10m, false, UserId, Now);

        var noQty = Assert.Throws<DomainValidationException>(() =>
            discrepancy.Resolve(ResolverId, Now, StockDiscrepancyResolutionType.StockAdjustment, "Adjusted", null, "ref-1"));
        Assert.Equal("discrepancy_adjustment_qty_required", noQty.Code);

        var noRef = Assert.Throws<DomainValidationException>(() =>
            discrepancy.Resolve(ResolverId, Now, StockDiscrepancyResolutionType.StockAdjustment, "Adjusted", 1, null));
        Assert.Equal("discrepancy_adjustment_ref_required", noRef.Code);
    }

    [Fact]
    public void Resolve_DocumentedResolutionWithAdjustmentDetails_Throws()
    {
        var discrepancy = PendingStockDiscrepancy.Create(
            TenantId, BranchId, SaleId, SaleItemId, "INV-1",
            ProductId, null, 1, 0, 10m, false, UserId, Now);

        var ex = Assert.Throws<DomainValidationException>(() =>
            discrepancy.Resolve(ResolverId, Now, StockDiscrepancyResolutionType.DocumentedResolution, "Doc only", 1, "ref-1"));
        Assert.Equal("invalid_discrepancy_resolution_type", ex.Code);
    }

    [Fact]
    public void Resolve_NotesWithNulCharacter_Throws()
    {
        var discrepancy = PendingStockDiscrepancy.Create(
            TenantId, BranchId, SaleId, SaleItemId, "INV-1",
            ProductId, null, 1, 0, 10m, false, UserId, Now);

        var ex = Assert.Throws<DomainValidationException>(() =>
            discrepancy.Resolve(ResolverId, Now, StockDiscrepancyResolutionType.DocumentedResolution, "bad\0note"));
        Assert.Equal("invalid_discrepancy_resolution_notes", ex.Code);
    }
}
