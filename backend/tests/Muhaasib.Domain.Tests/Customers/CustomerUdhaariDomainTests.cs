using FluentAssertions;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Tests.Customers;

public class CustomerUdhaariDomainTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid BranchId = Guid.NewGuid();
    private static readonly Guid OtherBranchId = Guid.NewGuid();
    private static readonly Guid CustomerId = Guid.NewGuid();
    private static readonly Guid AccountId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly DateOnly Today = new(2026, 12, 26);
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 5, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("+91 98765-43210", "9876543210")]
    [InlineData("09876543210", "9876543210")]
    [InlineData("919876543210", "9876543210")]
    [InlineData("98765 43210", "9876543210")]
    [InlineData("(98765)43210", "9876543210")]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    [InlineData("---", null)]
    public void PhoneNormalizer_CanonicalizesIndianFormats(string? raw, string? expected)
    {
        CustomerPhoneNormalizer.Normalize(raw).Should().Be(expected);
    }

    [Fact]
    public void Create_UnitemizedCredit_SucceedsWithoutPaymentAccount()
    {
        var udhaari = CustomerUdhaari.Create(
            TenantId, BranchId, CustomerId,
            CustomerUdhaariType.UnitemizedCredit,
            amount: 1250.50m,
            entryDate: Today,
            dueDate: Today.AddDays(15),
            notes: "Old notebook balance migrated verbally",
            reference: "NB-42",
            paymentMode: null,
            paymentAccountId: null,
            createdBy: UserId,
            createdAt: Now);

        udhaari.UdhaariType.Should().Be(CustomerUdhaariType.UnitemizedCredit);
        udhaari.UdhaariNumber.Should().StartWith("UDH-20261226-");
        udhaari.PaymentAccountId.Should().BeNull();
        udhaari.PaymentMode.Should().BeNull();
        udhaari.Amount.Should().Be(1250.50m);
    }

    [Fact]
    public void Create_CashGiven_RequiresPaymentModeAndAccount()
    {
        var missingAccount = () => CustomerUdhaari.Create(
            TenantId, BranchId, CustomerId,
            CustomerUdhaariType.CashGiven,
            500m, Today, null, "Cash loan", null,
            paymentMode: "Cash", paymentAccountId: null,
            UserId, Now);
        missingAccount.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("udhaari_payment_account_required");

        var missingMode = () => CustomerUdhaari.Create(
            TenantId, BranchId, CustomerId,
            CustomerUdhaariType.CashGiven,
            500m, Today, null, "Cash loan", null,
            paymentMode: null, paymentAccountId: AccountId,
            UserId, Now);
        missingMode.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("udhaari_payment_mode_required");
    }

    [Fact]
    public void Create_UnitemizedCredit_RejectsPaymentAccountAndMode()
    {
        var withAccount = () => CustomerUdhaari.Create(
            TenantId, BranchId, CustomerId,
            CustomerUdhaariType.UnitemizedCredit,
            500m, Today, null, "Balance due", null,
            paymentMode: null, paymentAccountId: AccountId,
            UserId, Now);
        withAccount.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("udhaari_payment_account_forbidden");

        var withMode = () => CustomerUdhaari.Create(
            TenantId, BranchId, CustomerId,
            CustomerUdhaariType.UnitemizedCredit,
            500m, Today, null, "Balance due", null,
            paymentMode: "Cash", paymentAccountId: null,
            UserId, Now);
        withMode.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("udhaari_payment_mode_forbidden");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-100)]
    [InlineData(10.123)]
    public void Create_RejectsInvalidAmounts(decimal amount)
    {
        var act = () => CustomerUdhaari.Create(
            TenantId, BranchId, CustomerId,
            CustomerUdhaariType.UnitemizedCredit,
            amount, Today, null, "Notes", null, null, null, UserId, Now);
        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_udhaari_amount");
    }

    [Fact]
    public void Create_RejectsDueDateBeforeEntryDateAndBlankNotes()
    {
        var badDue = () => CustomerUdhaari.Create(
            TenantId, BranchId, CustomerId,
            CustomerUdhaariType.UnitemizedCredit,
            100m, Today, Today.AddDays(-1), "Notes", null, null, null, UserId, Now);
        badDue.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_udhaari_due_date");

        var blankNotes = () => CustomerUdhaari.Create(
            TenantId, BranchId, CustomerId,
            CustomerUdhaariType.UnitemizedCredit,
            100m, Today, null, "   ", null, null, null, UserId, Now);
        blankNotes.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("udhaari_notes_required");
    }

    [Fact]
    public void Reversal_SetsPaymentAccountOnlyForCashGiven()
    {
        var unitemized = CustomerUdhaari.Create(
            TenantId, BranchId, CustomerId, CustomerUdhaariType.UnitemizedCredit,
            300m, Today, null, "Unitemized", null, null, null, UserId, Now);
        var cashGiven = CustomerUdhaari.Create(
            TenantId, BranchId, CustomerId, CustomerUdhaariType.CashGiven,
            700m, Today, null, "Cash given", null, "Cash", AccountId, UserId, Now);

        CustomerUdhaariReversal.Create(unitemized, Today, "Entered in error", UserId, Now)
            .PaymentAccountId.Should().BeNull();
        CustomerUdhaariReversal.Create(cashGiven, Today, "Customer returned cash", UserId, Now)
            .PaymentAccountId.Should().Be(AccountId);
    }

    [Fact]
    public void PaymentAllocation_EnforcesSingleTargetXor()
    {
        var paymentId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var saleId = Guid.NewGuid();
        var udhaariId = Guid.NewGuid();

        var bothNull = () => CustomerPaymentAllocation.Create(
            TenantId, CustomerId, paymentId, saleId: null,
            BranchId, BranchId, batchId, 100m, CustomerPaymentAllocationType.Manual,
            Today, UserId, customerUdhaariId: null);
        bothNull.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_allocation_target");

        var bothSet = () => CustomerPaymentAllocation.Create(
            TenantId, CustomerId, paymentId, saleId: saleId,
            BranchId, BranchId, batchId, 100m, CustomerPaymentAllocationType.Manual,
            Today, UserId, customerUdhaariId: udhaariId);
        bothSet.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_allocation_target");

        var udhaariOnly = CustomerPaymentAllocation.Create(
            TenantId, CustomerId, paymentId, saleId: null,
            BranchId, OtherBranchId, batchId, 100m, CustomerPaymentAllocationType.Manual,
            Today, UserId, customerUdhaariId: udhaariId);
        udhaariOnly.SaleId.Should().BeNull();
        udhaariOnly.CustomerUdhaariId.Should().Be(udhaariId);

        var rev = CustomerPaymentAllocationReversal.Create(udhaariOnly, Today, "Reversal", UserId, Now);
        rev.SaleId.Should().BeNull();
        rev.CustomerUdhaariId.Should().Be(udhaariId);
    }

    [Fact]
    public void PaymentReminder_RejectsSettingBothSaleAndUdhaari()
    {
        var act = () => PaymentReminder.Create(
            TenantId, CustomerId, BranchId, Guid.NewGuid(),
            PaymentReminderChannel.WhatsApp, 100m, Today, null,
            UserId, Today, Now, customerUdhaariId: Guid.NewGuid());
        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_reminder_target");
    }

    [Fact]
    public void FifoPlanner_DeterministicallyMixesInvoicesAndStandaloneUdhaari()
    {
        var udhaariOld = Guid.NewGuid();
        var saleMid = Guid.NewGuid();
        var udhaariNew = Guid.NewGuid();

        var payment = new OpenPaymentForAllocation(Guid.NewGuid(), BranchId, Today, Now, 1200m);
        var targets = new[]
        {
            new OpenReceivableForAllocation(udhaariNew, IsUdhaari: true, BranchId, new DateOnly(2026, 12, 20), Now.AddHours(3), 500m),
            new OpenReceivableForAllocation(saleMid, IsUdhaari: false, OtherBranchId, new DateOnly(2026, 12, 10), Now.AddHours(2), 800m),
            new OpenReceivableForAllocation(udhaariOld, IsUdhaari: true, BranchId, new DateOnly(2026, 12, 1), Now.AddHours(1), 600m),
        };

        var planned = CustomerPaymentFifoPlanner.PlanSinglePaymentForReceivables(payment, targets);
        planned.Should().HaveCount(2);

        planned[0].CustomerUdhaariId.Should().Be(udhaariOld);
        planned[0].SaleId.Should().BeNull();
        planned[0].Amount.Should().Be(600m);

        planned[1].SaleId.Should().Be(saleMid);
        planned[1].CustomerUdhaariId.Should().BeNull();
        planned[1].TargetBranchId.Should().Be(OtherBranchId);
        planned[1].Amount.Should().Be(600m);
    }

    [Fact]
    public void ApprovalThreshold_SupportsManualUdhaariThreshold()
    {
        ApprovalThreshold.NormalizeOperationType("ManualUdhaariThreshold")
            .Should().Be(ApprovalOperationTypes.ManualUdhaariThreshold);
    }

    [Theory]
    [InlineData("00919876543210", "9876543210")]
    [InlineData("0091-98765-43210", "9876543210")]
    [InlineData("+91 98765-43210", "9876543210")]
    [InlineData("09876543210", "9876543210")]
    public void PhoneNormalizer_Canonicalizes0091AndIndianPrefixes(string raw, string expected)
    {
        CustomerPhoneNormalizer.Normalize(raw).Should().Be(expected);
    }

    [Fact]
    public void Rehydrate_RejectsInvalidControlCharactersInUdhaariNumber()
    {
        var act = () => CustomerUdhaari.Rehydrate(
            Guid.NewGuid(), TenantId, BranchId, CustomerId, "UDH\0BAD",
            CustomerUdhaariType.UnitemizedCredit, 100m, Today, null,
            "Test note", null, null, null, null, false, UserId, Now);
        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_udhaari_number");
    }

    [Fact]
    public void FifoPlanner_UsesSaleTimeOrderingInstantForSameDayInvoices()
    {
        var earlierSale = Guid.NewGuid();
        var laterSale = Guid.NewGuid();
        var payment = new OpenPaymentForAllocation(Guid.NewGuid(), BranchId, Today, Now, 500m);

        var targets = new[]
        {
            // Recorded earlier, but sold later on the same local day
            new OpenInvoiceForAllocation(laterSale, BranchId, Now.AddHours(4), Now.AddMinutes(5), 500m),
            // Recorded later (e.g., backdated/restored), but sold earlier on the same local day
            new OpenInvoiceForAllocation(earlierSale, BranchId, Now.AddHours(1), Now.AddMinutes(30), 500m),
        };

        var planned = CustomerPaymentFifoPlanner.PlanSinglePayment(payment, targets);
        planned.Should().ContainSingle();
        planned[0].SaleId.Should().Be(earlierSale);
    }
}
