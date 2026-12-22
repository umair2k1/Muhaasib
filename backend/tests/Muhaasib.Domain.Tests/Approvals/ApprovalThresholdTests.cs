using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Purchasing;

namespace Muhaasib.Domain.Tests.Approvals;

public class ApprovalThresholdTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid OwnerId = Guid.NewGuid();
    private static readonly Guid WorkerId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_GlobalThreshold_NormalizesOperationAndRoundsAmount()
    {
        var threshold = ApprovalThreshold.Create(
            TenantId,
            "expensethreshold",
            workerUserId: null,
            thresholdAmount: 1500.556m,
            updatedByUserId: OwnerId,
            updatedAt: Now);

        Assert.Equal(ApprovalOperationTypes.ExpenseThreshold, threshold.OperationType);
        Assert.Null(threshold.WorkerUserId);
        Assert.Equal(1500.56m, threshold.ThresholdAmount);
        Assert.Equal(OwnerId, threshold.UpdatedByUserId);
        Assert.Equal(Now, threshold.UpdatedAt);
    }

    [Fact]
    public void Create_PerWorkerZeroThreshold_Allowed()
    {
        var threshold = ApprovalThreshold.Create(
            TenantId,
            ApprovalOperationTypes.SupplierPaymentThreshold,
            WorkerId,
            0m,
            OwnerId,
            Now);

        Assert.Equal(WorkerId, threshold.WorkerUserId);
        Assert.Equal(0m, threshold.ThresholdAmount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("BelowMspSale")]
    [InlineData("UnknownOp")]
    public void Create_UnsupportedOperationType_Throws(string op)
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            ApprovalThreshold.Create(TenantId, op, null, 100m, OwnerId, Now));

        Assert.Equal("invalid_approval_threshold_operation", ex.Code);
    }

    [Fact]
    public void Create_NegativeThreshold_Throws()
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            ApprovalThreshold.Create(TenantId, ApprovalOperationTypes.ExpenseThreshold, null, -0.01m, OwnerId, Now));

        Assert.Equal("invalid_approval_threshold", ex.Code);
    }

    [Fact]
    public void Create_EmptyWorkerUserId_Throws()
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            ApprovalThreshold.Create(TenantId, ApprovalOperationTypes.ExpenseThreshold, Guid.Empty, 100m, OwnerId, Now));

        Assert.Equal("invalid_worker_user_id", ex.Code);
    }

    [Fact]
    public void UpdateThreshold_UpdatesAmountAndTimestamp()
    {
        var threshold = ApprovalThreshold.Create(
            TenantId, ApprovalOperationTypes.ExpenseThreshold, WorkerId, 500m, OwnerId, Now);
        var later = Now.AddMinutes(10);
        var otherOwner = Guid.NewGuid();

        threshold.UpdateThreshold(2000.2m, otherOwner, later);

        Assert.Equal(2000.2m, threshold.ThresholdAmount);
        Assert.Equal(otherOwner, threshold.UpdatedByUserId);
        Assert.Equal(later, threshold.UpdatedAt);
    }

    [Theory]
    [InlineData("invoiced", PurchaseDocumentClassification.Invoiced)]
    [InlineData("INVOICED", PurchaseDocumentClassification.Invoiced)]
    [InlineData("unbilled", PurchaseDocumentClassification.Unbilled)]
    [InlineData("NO_FORMAL_INVOICE", PurchaseDocumentClassification.Unbilled)]
    [InlineData(" no_formal_invoice ", PurchaseDocumentClassification.Unbilled)]
    public void PurchaseDocumentClassification_NormalizesValuesAndAlias(string raw, string expected)
    {
        Assert.Equal(expected, PurchaseDocumentClassification.NormalizeOrThrow(raw));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ESTIMATE")]
    [InlineData("DRAFT")]
    public void PurchaseDocumentClassification_InvalidValue_Throws(string raw)
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            PurchaseDocumentClassification.NormalizeOrThrow(raw));

        Assert.Equal("invalid_document_classification", ex.Code);
    }
}
