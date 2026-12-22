using FluentAssertions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;

namespace Muhaasib.Domain.Tests.FinanceOps;

public class EmployeeAdvanceDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 22);

    [Fact]
    public void CreateApproved_SetsOwnerApprovalAttributionAndRoundsAmount()
    {
        var tenantId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var branchId = Guid.NewGuid();

        var advance = EmployeeAdvance.CreateApproved(
            tenantId, employeeId, branchId, "salaryadvance", 5000.555m, Today, " Festival advance ", ownerId, " DEV-1 ", Now);

        advance.AdvanceType.Should().Be(EmployeeAdvanceType.SalaryAdvance);
        advance.PrincipalAmount.Should().Be(5000.56m);
        advance.Status.Should().Be(EmployeeAdvanceStatus.Approved);
        advance.Notes.Should().Be("Festival advance");
        advance.CreatedByUserId.Should().Be(ownerId);
        advance.CreatedByDeviceId.Should().Be("DEV-1");
        advance.ApprovedByUserId.Should().Be(ownerId);
        advance.ApprovedByDeviceId.Should().Be("DEV-1");
        advance.ApprovedAt.Should().Be(Now);
        advance.DisbursedAt.Should().BeNull();
    }

    [Fact]
    public void CreateApproved_RejectsInvalidInputs()
    {
        var tenantId = Guid.NewGuid();
        var empId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();

        ((Action)(() => EmployeeAdvance.CreateApproved(tenantId, empId, null, "BadType", 1000m, Today, null, ownerId, "DEV-1", Now)))
            .Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_advance_type");

        ((Action)(() => EmployeeAdvance.CreateApproved(tenantId, empId, null, EmployeeAdvanceType.EmployeeLoan, 0m, Today, null, ownerId, "DEV-1", Now)))
            .Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_advance_amount");

        ((Action)(() => EmployeeAdvance.CreateApproved(tenantId, empId, null, EmployeeAdvanceType.EmployeeLoan, 1000m, Today, null, ownerId, "  ", Now)))
            .Should().Throw<DomainValidationException>().Which.Code.Should().Be("device_id_required");

        ((Action)(() => EmployeeAdvance.CreateApproved(tenantId, empId, Guid.Empty, EmployeeAdvanceType.SalaryAdvance, 1000m, Today, null, ownerId, "DEV-1", Now)))
            .Should().Throw<DomainValidationException>().Which.Code.Should().Be("branch_context_required");

        ((Action)(() => EmployeeAdvance.CreateApproved(tenantId, empId, null, EmployeeAdvanceType.SalaryAdvance, 1000m, Today, "bad\0note", ownerId, "DEV-1", Now)))
            .Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_advance_notes");

        ((Action)(() => EmployeeAdvance.CreateApproved(tenantId, empId, null, EmployeeAdvanceType.SalaryAdvance, 1000m, Today, new string('x', EmployeeAdvanceLimits.MaxNotesLength + 1), ownerId, "DEV-1", Now)))
            .Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_advance_notes");
    }

    [Fact]
    public void Lifecycle_Disburse_Settle_Reopen_And_Cancel_Guards()
    {
        var tenantId = Guid.NewGuid();
        var empId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var branchId = Guid.NewGuid();

        var advance = EmployeeAdvance.CreateApproved(
            tenantId, empId, branchId, EmployeeAdvanceType.EmployeeLoan, 10000m, Today, null, ownerId, "DEV-1", Now);

        advance.MarkDisbursed(ownerId, "DEV-2", branchId, Today, "cash", null, "REF-1", Now.AddMinutes(5));
        advance.Status.Should().Be(EmployeeAdvanceStatus.Disbursed);
        advance.DisbursementPaymentMode.Should().Be(ExpensePaymentMode.Cash);
        advance.DisbursementReference.Should().Be("REF-1");

        // Double disbursement blocked
        ((Action)(() => advance.MarkDisbursed(ownerId, "DEV-2", branchId, Today, "Cash", null, null, Now.AddMinutes(6))))
            .Should().Throw<DomainValidationException>().Which.Code.Should().Be("employee_advance_not_approved");

        // Cannot cancel after disbursement
        ((Action)(() => advance.Cancel(ownerId, "DEV-2", "No longer needed", Now.AddMinutes(7))))
            .Should().Throw<DomainValidationException>().Which.Code.Should().Be("employee_advance_cannot_cancel");

        // Negative balance blocked
        ((Action)(() => advance.ReconcileBalanceStatus(-0.01m, Now.AddMinutes(8))))
            .Should().Throw<DomainValidationException>().Which.Code.Should().Be("repayment_exceeds_outstanding");

        // Zero balance settles advance
        advance.ReconcileBalanceStatus(0m, Now.AddMinutes(9));
        advance.Status.Should().Be(EmployeeAdvanceStatus.Settled);
        advance.SettledAt.Should().Be(Now.AddMinutes(9));

        // Reopening (e.g., after repayment reversal) restores Disbursed
        advance.ReconcileBalanceStatus(2500m, Now.AddMinutes(10));
        advance.Status.Should().Be(EmployeeAdvanceStatus.Disbursed);
        advance.SettledAt.Should().BeNull();

        // Disbursement reversal cancels advance
        advance.MarkDisbursementReversed(ownerId, "DEV-2", "Wrong employee", Now.AddMinutes(11));
        advance.Status.Should().Be(EmployeeAdvanceStatus.Cancelled);
        advance.CancelReason.Should().Be("Wrong employee");

        // Undisbursed cancel works
        var draft = EmployeeAdvance.CreateApproved(
            tenantId, empId, branchId, EmployeeAdvanceType.SalaryAdvance, 2000m, Today, null, ownerId, "DEV-1", Now);
        draft.Cancel(ownerId, "DEV-1", "Cancelled before cash payout", Now.AddMinutes(2));
        draft.Status.Should().Be(EmployeeAdvanceStatus.Cancelled);
    }

    [Fact]
    public void LedgerEntry_EnforcesDirection_ExpenseLink_And_ReversalRules()
    {
        var tenantId = Guid.NewGuid();
        var advanceId = Guid.NewGuid();
        var empId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var expenseId = Guid.NewGuid();

        var disbursement = EmployeeAdvanceLedgerEntry.Create(
            tenantId, advanceId, empId, null, EmployeeAdvanceLedgerEntryType.Disbursement,
            5000m, Today, "Cash", null, null, null, "DISB-1", null, ownerId, "DEV-1", "OP-1", Now);
        disbursement.Debit.Should().Be(5000m);
        disbursement.Credit.Should().Be(0m);

        var salaryDeduction = EmployeeAdvanceLedgerEntry.Create(
            tenantId, advanceId, empId, null, EmployeeAdvanceLedgerEntryType.SalaryDeduction,
            2000m, Today, null, null, expenseId, null, "SAL-DEC", "Dec salary", ownerId, "DEV-1", "OP-2", Now);
        salaryDeduction.Debit.Should().Be(0m);
        salaryDeduction.Credit.Should().Be(2000m);
        salaryDeduction.LinkedExpenseId.Should().Be(expenseId);
        salaryDeduction.PaymentMode.Should().BeNull();

        // LinkedExpenseId forbidden on Repayment
        ((Action)(() => EmployeeAdvanceLedgerEntry.Create(
            tenantId, advanceId, empId, null, EmployeeAdvanceLedgerEntryType.Repayment,
            1000m, Today, "Cash", null, expenseId, null, null, null, ownerId, "DEV-1", "OP-3", Now)))
            .Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_employee_advance_record");

        // PaymentMode required on Repayment
        ((Action)(() => EmployeeAdvanceLedgerEntry.Create(
            tenantId, advanceId, empId, null, EmployeeAdvanceLedgerEntryType.Repayment,
            1000m, Today, null, null, null, null, null, null, ownerId, "DEV-1", "OP-4", Now)))
            .Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_payment_mode");

        // ReversedEntryId required on reversal
        ((Action)(() => EmployeeAdvanceLedgerEntry.Create(
            tenantId, advanceId, empId, null, EmployeeAdvanceLedgerEntryType.RepaymentReversal,
            1000m, Today, "Cash", null, null, null, null, null, ownerId, "DEV-1", "OP-5", Now)))
            .Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_employee_advance_record");

        // ReversedEntryId forbidden on non-reversal
        ((Action)(() => EmployeeAdvanceLedgerEntry.Create(
            tenantId, advanceId, empId, null, EmployeeAdvanceLedgerEntryType.Repayment,
            1000m, Today, "Cash", null, null, disbursement.Id, null, null, ownerId, "DEV-1", "OP-6", Now)))
            .Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_employee_advance_record");

        // Valid reversal flips direction
        var reversal = EmployeeAdvanceLedgerEntry.Create(
            tenantId, advanceId, empId, null, EmployeeAdvanceLedgerEntryType.RepaymentReversal,
            2000m, Today, null, null, null, salaryDeduction.Id, null, "Entered in error", ownerId, "DEV-1", "OP-7", Now);
        reversal.Debit.Should().Be(2000m);
        reversal.Credit.Should().Be(0m);
        reversal.ReversedEntryId.Should().Be(salaryDeduction.Id);
    }

    [Fact]
    public void Rehydrate_RejectsInconsistentStatusMetadata()
    {
        var id = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var empId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();

        // Settled without SettledAt
        ((Action)(() => EmployeeAdvance.Rehydrate(
            id, tenantId, empId, null, EmployeeAdvanceType.EmployeeLoan, 5000m, Today,
            EmployeeAdvanceStatus.Settled, null, ownerId, "D1", Now, ownerId, "D1", Now,
            ownerId, "D1", Now, Today, "Cash", null, null, settledAt: null,
            null, null, null, null, Now)))
            .Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_employee_advance_record");

        // Approved with disbursement fields
        ((Action)(() => EmployeeAdvance.Rehydrate(
            id, tenantId, empId, null, EmployeeAdvanceType.SalaryAdvance, 5000m, Today,
            EmployeeAdvanceStatus.Approved, null, ownerId, "D1", Now, ownerId, "D1", Now,
            ownerId, "D1", Now, Today, "Cash", null, null, null,
            null, null, null, null, Now)))
            .Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_employee_advance_record");
    }

    [Fact]
    public void PrecisionBounds_DisbursementDate_And_PartialBalanceVersionAdvance()
    {
        var tenantId = Guid.NewGuid();
        var empId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();

        // Exact max numeric(18,2) allowed; overflow rejected on create, rehydrate, and ledger
        var maxAdv = EmployeeAdvance.CreateApproved(
            tenantId, empId, null, EmployeeAdvanceType.EmployeeLoan, EmployeeAdvanceLimits.MaxAmount, Today, null, ownerId, "D1", Now);
        maxAdv.PrincipalAmount.Should().Be(EmployeeAdvanceLimits.MaxAmount);

        ((Action)(() => EmployeeAdvance.CreateApproved(
            tenantId, empId, null, EmployeeAdvanceType.EmployeeLoan, EmployeeAdvanceLimits.MaxAmount + 0.01m, Today, null, ownerId, "D1", Now)))
            .Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_advance_amount");

        ((Action)(() => EmployeeAdvance.Rehydrate(
            Guid.NewGuid(), tenantId, empId, null, EmployeeAdvanceType.EmployeeLoan, EmployeeAdvanceLimits.MaxAmount + 0.01m, Today,
            EmployeeAdvanceStatus.Approved, null, ownerId, "D1", Now, ownerId, "D1", Now,
            null, null, null, null, null, null, null, null, null, null, null, null, Now)))
            .Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_employee_advance_record");

        var maxEntry = EmployeeAdvanceLedgerEntry.Create(
            tenantId, maxAdv.Id, empId, null, EmployeeAdvanceLedgerEntryType.Disbursement,
            EmployeeAdvanceLimits.MaxAmount, Today, "Cash", null, null, null, null, null, ownerId, "D1", null, Now);
        maxEntry.Debit.Should().Be(EmployeeAdvanceLimits.MaxAmount);

        ((Action)(() => EmployeeAdvanceLedgerEntry.Create(
            tenantId, maxAdv.Id, empId, null, EmployeeAdvanceLedgerEntryType.Disbursement,
            EmployeeAdvanceLimits.MaxAmount + 0.01m, Today, "Cash", null, null, null, null, null, ownerId, "D1", null, Now)))
            .Should().Throw<DomainValidationException>().Which.Code.Should().Be("invalid_advance_amount");

        // Disbursement date before AdvanceDate rejected
        var adv = EmployeeAdvance.CreateApproved(
            tenantId, empId, null, EmployeeAdvanceType.SalaryAdvance, 1000m, Today, null, ownerId, "D1", Now);
        ((Action)(() => adv.MarkDisbursed(ownerId, "D1", null, Today.AddDays(-1), "Cash", null, null, Now)))
            .Should().Throw<DomainValidationException>().Which.Code.Should().Be("disbursement_date_before_advance_date");

        adv.MarkDisbursed(ownerId, "D1", null, Today, "Cash", null, null, Now);
        var updatedAtAfterDisburse = adv.UpdatedAt;

        // Partial balance change still advances UpdatedAt even with same clock timestamp
        adv.ReconcileBalanceStatus(800m, Now);
        adv.Status.Should().Be(EmployeeAdvanceStatus.Disbursed);
        adv.UpdatedAt.Should().BeAfter(updatedAtAfterDisburse);
    }
}
