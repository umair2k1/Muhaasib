using FluentAssertions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Domain.Tests.Wasooli;

public class WasooliDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 22);

    [Fact]
    public void Assignment_Lifecycle_Create_Update_Complete_And_Cancel_Guards()
    {
        var tenantId = Guid.NewGuid();
        var workerId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();

        var assignment = WasooliAssignment.Create(
            tenantId, workerId, customerId, ownerId, Now, branchId: null, targetAmount: 2500.555m, dueDate: Today.AddDays(3), notes: "Visit morning");

        assignment.Status.Should().Be(WasooliAssignmentStatus.Active);
        assignment.TargetAmount.Should().Be(2500.56m);
        assignment.Notes.Should().Be("Visit morning");

        assignment.UpdateDetails(3000m, true, Today.AddDays(5), true, "Updated", true, Now.AddMinutes(5));
        assignment.TargetAmount.Should().Be(3000m);
        assignment.DueDate.Should().Be(Today.AddDays(5));

        assignment.MarkCompleted(Now.AddMinutes(10));
        assignment.Status.Should().Be(WasooliAssignmentStatus.Completed);

        var actUpdateAfterComplete = () => assignment.UpdateDetails(100m, true, null, false, null, false, Now.AddMinutes(11));
        actUpdateAfterComplete.Should().Throw<DomainValidationException>().Which.Code.Should().Be("wasooli_assignment_not_active");

        var actCancelAfterComplete = () => assignment.Cancel(ownerId, "Too late", Now.AddMinutes(12));
        actCancelAfterComplete.Should().Throw<DomainValidationException>().Which.Code.Should().Be("wasooli_assignment_not_active");

        var second = WasooliAssignment.Create(tenantId, workerId, customerId, ownerId, Now);
        second.Cancel(ownerId, "Customer relocated", Now.AddMinutes(1));
        second.Status.Should().Be(WasooliAssignmentStatus.Cancelled);
        second.CancelReason.Should().Be("Customer relocated");
        second.CancelledByUserId.Should().Be(ownerId);
    }

    [Fact]
    public void Collection_Rejects_Credit_Mode_And_Distinguishes_Cash_From_Upi()
    {
        var tenantId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        var branchId = Guid.NewGuid();
        var workerId = Guid.NewGuid();

        var actCredit = () => WasooliCollection.Create(
            tenantId, Guid.NewGuid(), null, customerId, branchId, workerId, workerId,
            WasooliCollectionSource.WorkerDeclared, 500m, "Credit", Today, Now);
        actCredit.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_payment_mode");

        var cash = WasooliCollection.Create(
            tenantId, Guid.NewGuid(), null, customerId, branchId, workerId, workerId,
            WasooliCollectionSource.WorkerDeclared, 1500m, "cash", Today, Now);
        cash.PaymentMode.Should().Be("Cash");
        cash.IsCash.Should().BeTrue();

        var upi = WasooliCollection.Create(
            tenantId, Guid.NewGuid(), null, customerId, branchId, workerId, workerId,
            WasooliCollectionSource.WorkerDeclared, 750m, "upi", Today, Now);
        upi.PaymentMode.Should().Be("UPI");
        upi.IsCash.Should().BeFalse();
    }

    [Fact]
    public void Deposit_Verify_Shortfall_Reject_And_SelfVerification_Invariants()
    {
        var tenantId = Guid.NewGuid();
        var workerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var branchId = Guid.NewGuid();

        var deposit = WasooliDeposit.Submit(
            tenantId, workerId, branchId, 1000m, Today, workerId, Now, notes: "Handing over cash");
        deposit.Status.Should().Be(WasooliDepositStatus.PendingVerification);

        // Self-verification forbidden
        var selfVerify = () => deposit.Verify(workerId, 1000m, Now.AddMinutes(5));
        selfVerify.Should().Throw<DomainValidationException>().Which.Code.Should().Be("self_verification_not_allowed");

        // Excess above declared forbidden
        var overVerify = () => deposit.Verify(ownerId, 1100m, Now.AddMinutes(5));
        overVerify.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_verified_amount");

        // Zero verify should use Reject
        var zeroVerify = () => deposit.Verify(ownerId, 0m, Now.AddMinutes(5));
        zeroVerify.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_verified_amount");

        // Shortfall without reason forbidden
        var shortfallNoReason = () => deposit.Verify(ownerId, 900m, Now.AddMinutes(5), "   ");
        shortfallNoReason.Should().Throw<DomainValidationException>().Which.Code.Should().Be("discrepancy_reason_required");

        // Shortfall with reason succeeds and tracks exact discrepancy
        deposit.Verify(ownerId, 900m, Now.AddMinutes(5), "₹100 note torn and kept by worker");
        deposit.Status.Should().Be(WasooliDepositStatus.Verified);
        deposit.VerifiedAmount.Should().Be(900m);
        deposit.DiscrepancyAmount.Should().Be(100m);
        deposit.VerifiedByUserId.Should().Be(ownerId);

        // Re-verify forbidden
        var doubleVerify = () => deposit.Verify(ownerId, 900m, Now.AddMinutes(10));
        doubleVerify.Should().Throw<DomainValidationException>().Which.Code.Should().Be("wasooli_deposit_not_pending");

        // Reject requires reason and records zero verified
        var second = WasooliDeposit.Submit(tenantId, workerId, branchId, 500m, Today, workerId, Now);
        var rejectNoReason = () => second.Reject(ownerId, Now.AddMinutes(2), "");
        rejectNoReason.Should().Throw<DomainValidationException>().Which.Code.Should().Be("discrepancy_reason_required");

        second.Reject(ownerId, Now.AddMinutes(2), "Cash not received");
        second.Status.Should().Be(WasooliDepositStatus.Rejected);
        second.VerifiedAmount.Should().Be(0m);
        second.DiscrepancyAmount.Should().Be(500m);
    }

    [Fact]
    public void Deposit_DirectEntry_Allows_Owner_As_Recorder_And_Verifier()
    {
        var deposit = WasooliDeposit.CreateDirectEntryVerified(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1200m, Today, Guid.NewGuid(), Now, "Direct handover");

        deposit.Source.Should().Be(WasooliDepositSource.OwnerDirectEntry);
        deposit.Status.Should().Be(WasooliDepositStatus.Verified);
        deposit.DeclaredDepositAmount.Should().Be(1200m);
        deposit.VerifiedAmount.Should().Be(1200m);
        deposit.DiscrepancyAmount.Should().Be(0m);
        deposit.SubmittedByUserId.Should().Be(deposit.VerifiedByUserId!.Value);

        // Rehydrate accepts OwnerDirectEntry with matching recorder/verifier
        var rehydrated = WasooliDeposit.Rehydrate(
            deposit.Id, deposit.TenantId, deposit.WorkerUserId, deposit.BranchId,
            deposit.DeclaredDepositAmount, deposit.VerifiedAmount, deposit.DiscrepancyAmount,
            deposit.Source, deposit.Status, deposit.DepositDate,
            deposit.SubmittedByUserId, deposit.SubmittedAt, deposit.VerifiedByUserId, deposit.VerifiedAt,
            deposit.Notes, deposit.VerificationNotes);
        rehydrated.VerifiedAmount.Should().Be(1200m);

        // Rehydrate rejects WorkerSubmitted with matching worker/verifier
        var badRehydrate = () => WasooliDeposit.Rehydrate(
            Guid.NewGuid(), deposit.TenantId, deposit.WorkerUserId, deposit.BranchId,
            500m, 500m, 0m,
            WasooliDepositSource.WorkerSubmitted, WasooliDepositStatus.Verified, Today,
            deposit.WorkerUserId, Now, deposit.WorkerUserId, Now, null, null);
        badRehydrate.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_wasooli_deposit_record");
    }

    [Fact]
    public void WorkerCashLedger_SpecExample_1500_Collected_1000_Deposited_Leaves_500()
    {
        var tenantId = Guid.NewGuid();
        var workerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var branchId = Guid.NewGuid();

        var entryIn = WorkerCashLedgerEntry.CreateDebit(
            tenantId, workerId, branchId, WorkerCashLedgerEntryType.CollectionDeclared,
            1500m, Today, Guid.NewGuid(), workerId, Now);
        var entryOut = WorkerCashLedgerEntry.CreateCredit(
            tenantId, workerId, branchId, WorkerCashLedgerEntryType.DepositVerified,
            1000m, Today, Guid.NewGuid(), ownerId, Now.AddHours(2));

        var entries = new[] { entryIn, entryOut };
        var balance = entries.Sum(e => e.Debit - e.Credit);

        balance.Should().Be(500m);

        // Entry type side mismatch rejected
        var wrongSide = () => WorkerCashLedgerEntry.CreateDebit(
            tenantId, workerId, branchId, WorkerCashLedgerEntryType.DepositVerified,
            100m, Today, Guid.NewGuid(), ownerId, Now);
        wrongSide.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_ledger_entry_type");
    }

    [Fact]
    public void Rehydrate_Rejects_Excess_Precision_And_Out_Of_Range_Amounts()
    {
        var tenantId = Guid.NewGuid();
        var workerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var branchId = Guid.NewGuid();

        var badDeposit = () => WasooliDeposit.Rehydrate(
            Guid.NewGuid(), tenantId, workerId, branchId,
            1m, 0.995m, 0.005m,
            WasooliDepositSource.WorkerSubmitted, WasooliDepositStatus.Verified, Today,
            workerId, Now, ownerId, Now.AddMinutes(1), null, "Rounding mismatch");
        badDeposit.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_wasooli_deposit_record");

        var tinyLedger = () => WorkerCashLedgerEntry.Rehydrate(
            1, tenantId, workerId, branchId, WorkerCashLedgerEntryType.CollectionDeclared,
            0.001m, 0m, Today, Guid.NewGuid(), null, "ref", workerId, Now);
        tinyLedger.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_amount");

        var hugeLedger = () => WorkerCashLedgerEntry.Rehydrate(
            1, tenantId, workerId, branchId, WorkerCashLedgerEntryType.CollectionDeclared,
            WorkerCashLedgerEntry.MaxAmount + 0.01m, 0m, Today, Guid.NewGuid(), null, "ref", workerId, Now);
        hugeLedger.Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_amount");
    }
}
