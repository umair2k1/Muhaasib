using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Tests.Cash;

public class CashDomainTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid BranchA = Guid.NewGuid();
    private static readonly Guid BranchB = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid OwnerId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 22);

    [Fact]
    public void FinancialAccount_RejectsFullBankAccountNumber_AcceptsLast4Only()
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            FinancialAccount.Create(
                TenantId, "BNK-HDFC", "HDFC Current", FinancialAccountType.Bank,
                OwnerId, Now, bankName: "HDFC", accountNumberLast4: "1234567890"));
        Assert.Equal("invalid_financial_account", ex.Code);

        var ok = FinancialAccount.Create(
            TenantId, "bnk-hdfc", "HDFC Current", FinancialAccountType.Bank,
            OwnerId, Now, bankName: "HDFC", accountNumberLast4: "4321");
        Assert.Equal("BNK-HDFC", ok.Code);
        Assert.Equal("4321", ok.AccountNumberLast4);
    }

    [Fact]
    public void FinancialAccount_ShopCashRequiresBranch_WorkerCashRequiresWorkerUser()
    {
        Assert.Throws<DomainValidationException>(() =>
            FinancialAccount.Create(TenantId, "CASH-A", "Shop A", FinancialAccountType.ShopCash, OwnerId, Now));

        Assert.Throws<DomainValidationException>(() =>
            FinancialAccount.Create(TenantId, "WCASH-1", "Worker 1", FinancialAccountType.WorkerCash, OwnerId, Now));

        var systemAcct = FinancialAccount.Create(
            TenantId, "CLR-PENDING", "Pending Verification Clearing",
            FinancialAccountType.PendingVerificationClearing, OwnerId, Now, isSystem: true);
        Assert.Throws<DomainValidationException>(() => systemAcct.Deactivate(Now));
    }

    [Fact]
    public void InternalTransfer_PostsBalancedDoubleSidedLedgerEntries_WithNoPnlImpact()
    {
        var shopCash = FinancialAccount.Create(
            TenantId, "CASH-A", "Shop A Cash", FinancialAccountType.ShopCash, OwnerId, Now, branchId: BranchA);
        var bank = FinancialAccount.Create(
            TenantId, "BNK-MAIN", "Main Bank", FinancialAccountType.Bank, OwnerId, Now, accountNumberLast4: "9876");

        var transfer = InternalTransfer.Create(
            TenantId, "ITR-20261222-00000001", shopCash.Id, BranchA, bank.Id, null,
            3000m, Today, UserId, Now, reference: "DEP-01", notes: "Evening bank deposit",
            deviceId: "dev-1", operationId: "op-1");

        var (outEntry, inEntry) = FinancialAccountLedgerEntry.CreateInternalTransferPair(
            TenantId, transfer.Id, shopCash.Id, BranchA, bank.Id, null,
            transfer.Amount, Today, transfer.Notes, UserId, "dev-1", "op-1", Now);

        Assert.Equal(FinancialAccountLedgerEntryType.TransferOut, outEntry.EntryType);
        Assert.Equal(0m, outEntry.Debit);
        Assert.Equal(3000m, outEntry.Credit);
        Assert.Equal(shopCash.Id, outEntry.AccountId);

        Assert.Equal(FinancialAccountLedgerEntryType.TransferIn, inEntry.EntryType);
        Assert.Equal(3000m, inEntry.Debit);
        Assert.Equal(0m, inEntry.Credit);
        Assert.Equal(bank.Id, inEntry.AccountId);

        // Double-sided sum must balance to zero (no revenue/expense impact)
        Assert.Equal(outEntry.Debit + inEntry.Debit, outEntry.Credit + inEntry.Credit);
        Assert.Equal(transfer.Id, outEntry.TransferId);
        Assert.Equal(transfer.Id, inEntry.TransferId);
    }

    [Fact]
    public void InternalTransfer_ReversalSwapsAccounts_AndCannotReverseAReversal()
    {
        var shopA = Guid.NewGuid();
        var shopB = Guid.NewGuid();
        var original = InternalTransfer.Create(
            TenantId, "ITR-20261222-ORIG", shopA, BranchA, shopB, BranchB,
            1500m, Today, UserId, Now);

        Assert.Throws<DomainValidationException>(() =>
            InternalTransfer.CreateReversal(original, "ITR-REV", Today, "   ", OwnerId, Now));

        var reversal = InternalTransfer.CreateReversal(original, "ITR-20261222-REV", Today, "Wrong shop selected", OwnerId, Now);
        Assert.Equal(original.ToAccountId, reversal.FromAccountId);
        Assert.Equal(original.FromAccountId, reversal.ToAccountId);
        Assert.Equal(original.Amount, reversal.Amount);
        Assert.Equal(original.Id, reversal.ReversalOfTransferId);

        var (revOut, revIn) = FinancialAccountLedgerEntry.CreateInternalTransferReversalPair(
            TenantId, reversal.Id, reversal.FromAccountId, reversal.FromBranchId,
            reversal.ToAccountId, reversal.ToBranchId, reversal.Amount, Today,
            reversal.ReversalReason, OwnerId, "dev-owner", "op-rev", Now);
        Assert.Equal(revOut.Credit, revIn.Debit);
        Assert.Equal(1500m, revOut.Credit);

        Assert.Throws<DomainValidationException>(() =>
            InternalTransfer.CreateReversal(reversal, "ITR-REV2", Today, "Double reverse", OwnerId, Now));
    }

    [Fact]
    public void InternalTransfer_RejectsSameAccount_AndNonPositiveOrOver2dpAmounts()
    {
        var acct = Guid.NewGuid();
        Assert.Throws<DomainValidationException>(() =>
            InternalTransfer.Create(TenantId, "ITR-1", acct, BranchA, acct, BranchA, 100m, Today, UserId, Now));

        Assert.Throws<DomainValidationException>(() =>
            InternalTransfer.Create(TenantId, "ITR-2", acct, BranchA, Guid.NewGuid(), BranchB, 0m, Today, UserId, Now));

        Assert.Throws<DomainValidationException>(() =>
            InternalTransfer.Create(TenantId, "ITR-3", acct, BranchA, Guid.NewGuid(), BranchB, 10.123m, Today, UserId, Now));
    }

    [Fact]
    public void DailyCashSession_ExactMatchClosesImmediately_DiscrepancyRequiresReasonAndOwnerApproval()
    {
        // Spec example: opening 10,000 + sales 5,000 + payments 2,000 - expenses 1,000 - deposit 3,000 = expected 13,000
        var matched = DailyCashSession.Open(TenantId, BranchA, Today, 10000m, UserId, Now, "Morning float", "dev-1");
        matched.SubmitClosing(expectedClosingCash: 13000m, countedClosingCash: 13000m, discrepancyReason: null, UserId, Now.AddHours(9), "dev-1");
        Assert.Equal(DailyCashSessionStatus.Closed, matched.Status);
        Assert.Equal(0m, matched.DiscrepancyAmount);
        Assert.NotNull(matched.ClosedAt);

        // Owner reopen requires reason
        Assert.Throws<DomainValidationException>(() => matched.Reopen(OwnerId, Now.AddHours(10), ""));
        matched.Reopen(OwnerId, Now.AddHours(10), "Late cash refund adjustment", "dev-owner");
        Assert.Equal(DailyCashSessionStatus.Open, matched.Status);
        Assert.Equal(1, matched.ReopenCount);
        Assert.Null(matched.ClosedAt);

        // Discrepancy requires explanation
        Assert.Throws<DomainValidationException>(() =>
            matched.SubmitClosing(expectedClosingCash: 13000m, countedClosingCash: 12800m, discrepancyReason: "  ", UserId, Now.AddHours(11), "dev-1"));

        matched.SubmitClosing(expectedClosingCash: 13000m, countedClosingCash: 12800m, discrepancyReason: "₹200 loose change short", UserId, Now.AddHours(11), "dev-1");
        Assert.Equal(DailyCashSessionStatus.PendingApproval, matched.Status);
        Assert.Equal(-200m, matched.DiscrepancyAmount);
        Assert.Null(matched.ClosedAt);

        // Stale expected cash blocks approval
        var staleEx = Assert.Throws<DomainValidationException>(() =>
            matched.ApproveClosing(currentExpectedClosingCash: 13500m, OwnerId, Now.AddHours(12), "ok", "dev-owner"));
        Assert.Equal("cash_closing_expected_changed", staleEx.Code);

        // Matching expected cash approves and closes
        matched.ApproveClosing(currentExpectedClosingCash: 13000m, OwnerId, Now.AddHours(12), "Accepted shortage", "dev-owner");
        Assert.Equal(DailyCashSessionStatus.Closed, matched.Status);
        Assert.Equal(OwnerId, matched.ApprovedByUserId);
        Assert.NotNull(matched.ClosedAt);
    }

    [Fact]
    public void DailyCashSession_Rehydrate_RejectsCorruptClosingSnapshot()
    {
        // Closed with mismatched discrepancy and missing approval metadata
        Assert.Throws<DomainValidationException>(() =>
            DailyCashSession.Rehydrate(
                Guid.NewGuid(), TenantId, BranchA, Today, DailyCashSessionStatus.Closed,
                1000m, null, UserId, "dev-1", Now,
                expectedClosingCash: 100m, countedClosingCash: 90m, discrepancyAmount: 0m,
                discrepancyReason: null, submittedByUserId: UserId, submittedByDeviceId: "dev-1",
                submittedAt: Now, approvedByUserId: null, approvedByDeviceId: null,
                approvedAt: null, approvalNotes: null, closedAt: Now,
                reopenCount: 0, lastReopenedByUserId: null, lastReopenedByDeviceId: null,
                lastReopenedAt: null, lastReopenReason: null));

        // Closed with non-zero discrepancy but missing owner approval
        Assert.Throws<DomainValidationException>(() =>
            DailyCashSession.Rehydrate(
                Guid.NewGuid(), TenantId, BranchA, Today, DailyCashSessionStatus.Closed,
                1000m, null, UserId, "dev-1", Now,
                expectedClosingCash: 100m, countedClosingCash: 90m, discrepancyAmount: -10m,
                discrepancyReason: "Short", submittedByUserId: UserId, submittedByDeviceId: "dev-1",
                submittedAt: Now, approvedByUserId: null, approvedByDeviceId: null,
                approvedAt: null, approvalNotes: null, closedAt: Now,
                reopenCount: 0, lastReopenedByUserId: null, lastReopenedByDeviceId: null,
                lastReopenedAt: null, lastReopenReason: null));

        // Valid reopened Open session remains accepted
        var reopened = DailyCashSession.Rehydrate(
            Guid.NewGuid(), TenantId, BranchA, Today, DailyCashSessionStatus.Open,
            1000m, null, UserId, "dev-1", Now,
            expectedClosingCash: 100m, countedClosingCash: 100m, discrepancyAmount: 0m,
            discrepancyReason: null, submittedByUserId: UserId, submittedByDeviceId: "dev-1",
            submittedAt: Now, approvedByUserId: null, approvedByDeviceId: null,
            approvedAt: null, approvalNotes: null, closedAt: null,
            reopenCount: 1, lastReopenedByUserId: OwnerId, lastReopenedByDeviceId: "dev-owner",
            lastReopenedAt: Now, lastReopenReason: "Fix late posting");
        Assert.Equal(DailyCashSessionStatus.Open, reopened.Status);
        Assert.Equal(1, reopened.ReopenCount);
    }
}
