using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Domain.Tests.Inventory;

public class StockCountSessionTests
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly DateTimeOffset _now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_ValidInputs_StartsAsDraft()
    {
        var session = StockCountSession.Create(_tenantId, _branchId, "CNT-20261218-ABC123", _userId, _now, "Monthly count");

        Assert.Equal(StockCountStatus.Draft, session.Status);
        Assert.Equal("CNT-20261218-ABC123", session.CountNumber);
        Assert.Equal("Monthly count", session.Notes);
        Assert.Empty(session.Lines);
    }

    [Fact]
    public void AddOrUpdateLine_ComputesVarianceAndUpdatesExistingLine()
    {
        var session = StockCountSession.Create(_tenantId, _branchId, "CNT-1", _userId, _now);
        var productId = Guid.NewGuid();

        var line = session.AddOrUpdateLine(productId, null, systemQty: 10, countedQty: 8, unitCost: 250.50m, notes: "Missing 2");
        Assert.Equal(-2, line.VarianceQty);
        Assert.Equal(-501.00m, line.VarianceValue);

        session.AddOrUpdateLine(productId, null, systemQty: 10, countedQty: 13, unitCost: 250.50m, notes: "Found 3 extra");
        Assert.Single(session.Lines);
        Assert.Equal(3, session.Lines[0].VarianceQty);
        Assert.Equal(751.50m, session.Lines[0].VarianceValue);
        Assert.Equal("Found 3 extra", session.Lines[0].Notes);
    }

    [Fact]
    public void AddOrUpdateLine_NegativeCountedQty_Throws()
    {
        var session = StockCountSession.Create(_tenantId, _branchId, "CNT-1", _userId, _now);

        var ex = Assert.Throws<DomainValidationException>(() => session.AddOrUpdateLine(Guid.NewGuid(), null, 5, -1, 100m));
        Assert.Equal("invalid_counted_qty", ex.Code);
    }

    [Fact]
    public void Reconcile_EmptySession_Throws()
    {
        var session = StockCountSession.Create(_tenantId, _branchId, "CNT-1", _userId, _now);

        var ex = Assert.Throws<DomainValidationException>(() => session.Reconcile(_userId, _now));
        Assert.Equal("stock_count_empty", ex.Code);
    }

    [Fact]
    public void Reconcile_ThenModify_Throws()
    {
        var session = StockCountSession.Create(_tenantId, _branchId, "CNT-1", _userId, _now);
        session.AddOrUpdateLine(Guid.NewGuid(), null, 10, 9, 50m);

        session.Reconcile(_userId, _now.AddMinutes(10));

        Assert.Equal(StockCountStatus.Reconciled, session.Status);
        Assert.Equal(_userId, session.ReconciledBy);

        var addEx = Assert.Throws<DomainValidationException>(() => session.AddOrUpdateLine(Guid.NewGuid(), null, 1, 1, 10m));
        Assert.Equal("stock_count_not_draft", addEx.Code);

        var cancelEx = Assert.Throws<DomainValidationException>(() => session.Cancel(_userId, _now.AddMinutes(20), "Oops"));
        Assert.Equal("stock_count_not_draft", cancelEx.Code);
    }

    [Fact]
    public void Cancel_RequiresReason_AndBlocksReconcile()
    {
        var session = StockCountSession.Create(_tenantId, _branchId, "CNT-1", _userId, _now);
        session.AddOrUpdateLine(Guid.NewGuid(), null, 5, 5, 20m);

        var emptyReasonEx = Assert.Throws<DomainValidationException>(() => session.Cancel(_userId, _now, "  "));
        Assert.Equal("invalid_cancel_reason", emptyReasonEx.Code);

        session.Cancel(_userId, _now.AddMinutes(5), "Recount scheduled");
        Assert.Equal(StockCountStatus.Cancelled, session.Status);
        Assert.Equal("Recount scheduled", session.CancelReason);

        var reconcileEx = Assert.Throws<DomainValidationException>(() => session.Reconcile(_userId, _now.AddMinutes(6)));
        Assert.Equal("stock_count_not_draft", reconcileEx.Code);
    }
}
