using FluentAssertions;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Domain.Tests.Customers;

public class CustomerAccountPaymentAndFifoTests
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _customerId = Guid.NewGuid();
    private readonly Guid _shopAId = Guid.NewGuid();
    private readonly Guid _shopBId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly DateOnly _today = new(2026, 12, 19);
    private readonly DateTimeOffset _now = new(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AccountPayment_Create_ValidatesAndNormalizesFields()
    {
        var payment = CustomerAccountPayment.Create(
            _tenantId,
            _customerId,
            _shopAId,
            1250.50m,
            "  upi  ",
            _today,
            _userId,
            "  UTR-9988  ",
            "  advance deposit  ",
            _now,
            "  dev-1 ",
            " op-1 ",
            " idem-1 ");

        payment.PaymentMode.Should().Be(PaymentMode.UPI);
        payment.Amount.Should().Be(1250.50m);
        payment.Reference.Should().Be("UTR-9988");
        payment.Notes.Should().Be("advance deposit");
        payment.DeviceId.Should().Be("dev-1");
        payment.OperationId.Should().Be("op-1");
        payment.IdempotencyKey.Should().Be("idem-1");
    }

    [Theory]
    [InlineData("Credit")]
    [InlineData("credit")]
    [InlineData("SavingsRedemption")]
    [InlineData("savingsredemption")]
    [InlineData("UnknownMode")]
    [InlineData("")]
    public void AccountPayment_Create_RejectsCreditSavingsRedemptionOrUnknownPaymentMode(string invalidMode)
    {
        var act = () => CustomerAccountPayment.Create(
            _tenantId, _customerId, _shopAId, 100m, invalidMode, _today, _userId, createdAt: _now);

        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_payment_mode");
    }

    [Fact]
    public void AccountPayment_Rehydrate_RejectsSavingsRedemption()
    {
        var act = () => CustomerAccountPayment.Rehydrate(
            Guid.NewGuid(), _tenantId, _customerId, _shopAId, 100m,
            PaymentMode.SavingsRedemption, _today, null, null, _userId, _now);

        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_payment_mode");
    }

    [Fact]
    public void FifoPlanner_UsesIstDefaultTimeZone_InsteadOfUtcDate()
    {
        // 2026-12-18 19:30 UTC is 2026-12-19 01:00 IST (same business day as 2026-12-19 06:00 IST).
        // Earlier-created sale at 2026-12-19 00:30 IST (2026-12-18 19:00 UTC) must still allocate first;
        // an invoice dated 2026-12-19 00:30 UTC (06:00 IST) is newer.
        var earlierIst = new OpenInvoiceForAllocation(
            Guid.Parse("00000000-0000-0000-0000-000000000010"), _shopAId,
            new DateTimeOffset(2026, 12, 18, 19, 30, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 18, 19, 30, 0, TimeSpan.Zero), 200m);
        var udhaariSameIstDayEarlierCreated = new OpenReceivableForAllocation(
            Guid.Parse("00000000-0000-0000-0000-000000000011"), true, _shopAId,
            new DateOnly(2026, 12, 19),
            new DateTimeOffset(2026, 12, 18, 18, 30, 0, TimeSpan.Zero), 150m);
        var payment = new OpenPaymentForAllocation(Guid.NewGuid(), _shopAId, new DateOnly(2026, 12, 19), _now, 150m);

        var plan = CustomerPaymentFifoPlanner.PlanSinglePaymentForReceivables(
            payment,
            new[]
            {
                new OpenReceivableForAllocation(earlierIst.SaleId, false, _shopAId,
                    DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(earlierIst.SaleDate, TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata")).DateTime),
                    earlierIst.CreatedAt, earlierIst.RemainingBalance, earlierIst.SaleDate),
                udhaariSameIstDayEarlierCreated
            });

        // Both have IST date 2026-12-19, so udhaari (created at 18:30Z) precedes sale (19:30Z).
        plan.Should().ContainSingle().Which.CustomerUdhaariId.Should().Be(udhaariSameIstDayEarlierCreated.TargetId);

        // And PlanSinglePayment executes cleanly with both default (IST) and explicit UTC timezone.
        CustomerPaymentFifoPlanner.PlanSinglePayment(payment, new[] { earlierIst })
            .Should().ContainSingle().Which.SaleId.Should().Be(earlierIst.SaleId);
        CustomerPaymentFifoPlanner.PlanSinglePayment(payment, new[] { earlierIst }, TimeZoneInfo.Utc)
            .Should().ContainSingle().Which.SaleId.Should().Be(earlierIst.SaleId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-50)]
    public void AccountPayment_Create_RejectsNonPositiveAmount(decimal amount)
    {
        var act = () => CustomerAccountPayment.Create(
            _tenantId, _customerId, _shopAId, amount, PaymentMode.Cash, _today, _userId, createdAt: _now);

        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_payment_amount");
    }

    [Fact]
    public void AccountPayment_Create_RejectsInvalidCharactersInReferenceOrNotes()
    {
        var refAct = () => CustomerAccountPayment.Create(
            _tenantId, _customerId, _shopAId, 100m, PaymentMode.Cash, _today, _userId,
            reference: "bad\0ref", createdAt: _now);
        refAct.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_payment_reference");

        var notesAct = () => CustomerAccountPayment.Create(
            _tenantId, _customerId, _shopAId, 100m, PaymentMode.Cash, _today, _userId,
            notes: new string('x', CustomerAccountPayment.MaxNotesLength + 1), createdAt: _now);
        notesAct.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_payment_notes");
    }

    [Fact]
    public void Allocation_Create_NormalizesTypeAndRejectsInvalidValues()
    {
        var paymentId = Guid.NewGuid();
        var saleId = Guid.NewGuid();
        var batchId = Guid.NewGuid();

        var alloc = CustomerPaymentAllocation.Create(
            _tenantId, _customerId, paymentId, saleId, _shopAId, _shopBId,
            batchId, 300m, "fifo", _today, _userId, "  auto  ", _now);

        alloc.AllocationType.Should().Be(CustomerPaymentAllocationType.Fifo);
        alloc.SourceBranchId.Should().Be(_shopAId);
        alloc.TargetBranchId.Should().Be(_shopBId);
        alloc.Notes.Should().Be("auto");

        var badType = () => CustomerPaymentAllocation.Create(
            _tenantId, _customerId, paymentId, saleId, _shopAId, _shopBId,
            batchId, 300m, "LIFO", _today, _userId, createdAt: _now);
        badType.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_allocation_type");

        var badAmount = () => CustomerPaymentAllocation.Create(
            _tenantId, _customerId, paymentId, saleId, _shopAId, _shopBId,
            batchId, 0m, CustomerPaymentAllocationType.Manual, _today, _userId, createdAt: _now);
        badAmount.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_allocation_amount");
    }

    [Fact]
    public void FifoPlanner_SinglePayment_AllocatesOldestMixedShopInvoicesFirst()
    {
        var invShopB_Day1 = new OpenInvoiceForAllocation(Guid.Parse("00000000-0000-0000-0000-000000000001"), _shopBId, _now.AddDays(-5), _now.AddDays(-5), 400m);
        var invShopA_Day2 = new OpenInvoiceForAllocation(Guid.Parse("00000000-0000-0000-0000-000000000002"), _shopAId, _now.AddDays(-3), _now.AddDays(-3), 500m);
        var invShopB_Day2_TieBreak = new OpenInvoiceForAllocation(Guid.Parse("00000000-0000-0000-0000-000000000003"), _shopBId, _now.AddDays(-3), _now.AddDays(-3).AddMinutes(10), 600m);
        var invShopA_Day3 = new OpenInvoiceForAllocation(Guid.Parse("00000000-0000-0000-0000-000000000004"), _shopAId, _now.AddDays(-1), _now.AddDays(-1), 700m);

        var payment = new OpenPaymentForAllocation(Guid.NewGuid(), _shopAId, _today, _now, 1100m);

        // Intentionally shuffled order to verify deterministic sorting.
        var plan = CustomerPaymentFifoPlanner.PlanSinglePayment(
            payment,
            new[] { invShopA_Day3, invShopB_Day2_TieBreak, invShopA_Day2, invShopB_Day1 });

        plan.Should().HaveCount(3);
        plan[0].Should().Be(new PlannedPaymentAllocation(payment.PaymentId, _shopAId, invShopB_Day1.SaleId, _shopBId, 400m));
        plan[1].Should().Be(new PlannedPaymentAllocation(payment.PaymentId, _shopAId, invShopA_Day2.SaleId, _shopAId, 500m));
        plan[2].Should().Be(new PlannedPaymentAllocation(payment.PaymentId, _shopAId, invShopB_Day2_TieBreak.SaleId, _shopBId, 200m));
        plan.Sum(p => p.Amount).Should().Be(1100m);
    }

    [Fact]
    public void FifoPlanner_MultiplePayments_ConsumesOldestPaymentAndOldestBillFirst()
    {
        var olderPayment = new OpenPaymentForAllocation(
            Guid.Parse("10000000-0000-0000-0000-000000000001"), _shopAId, _today.AddDays(-2), _now.AddDays(-2), 500m);
        var newerPayment = new OpenPaymentForAllocation(
            Guid.Parse("10000000-0000-0000-0000-000000000002"), _shopBId, _today.AddDays(-1), _now.AddDays(-1), 800m);

        var oldestBill = new OpenInvoiceForAllocation(
            Guid.Parse("20000000-0000-0000-0000-000000000001"), _shopBId, _now.AddDays(-10), _now.AddDays(-10), 300m);
        var middleBill = new OpenInvoiceForAllocation(
            Guid.Parse("20000000-0000-0000-0000-000000000002"), _shopAId, _now.AddDays(-6), _now.AddDays(-6), 400m);
        var newestBill = new OpenInvoiceForAllocation(
            Guid.Parse("20000000-0000-0000-0000-000000000003"), _shopBId, _now.AddDays(-3), _now.AddDays(-3), 250m);

        var plan = CustomerPaymentFifoPlanner.PlanMultiplePayments(
            new[] { newerPayment, olderPayment },
            new[] { newestBill, middleBill, oldestBill });

        // Total open bills = 950; total payments = 1300 -> 350 remains unallocated on newerPayment.
        plan.Should().HaveCount(4);
        plan[0].Should().Be(new PlannedPaymentAllocation(olderPayment.PaymentId, _shopAId, oldestBill.SaleId, _shopBId, 300m));
        plan[1].Should().Be(new PlannedPaymentAllocation(olderPayment.PaymentId, _shopAId, middleBill.SaleId, _shopAId, 200m));
        plan[2].Should().Be(new PlannedPaymentAllocation(newerPayment.PaymentId, _shopBId, middleBill.SaleId, _shopAId, 200m));
        plan[3].Should().Be(new PlannedPaymentAllocation(newerPayment.PaymentId, _shopBId, newestBill.SaleId, _shopBId, 250m));
        plan.Sum(p => p.Amount).Should().Be(950m);
    }

    [Fact]
    public void FifoPlanner_SkipsZeroBalanceInvoicesAndPayments()
    {
        var zeroPay = new OpenPaymentForAllocation(Guid.NewGuid(), _shopAId, _today, _now, 0m);
        var paidInv = new OpenInvoiceForAllocation(Guid.NewGuid(), _shopAId, _now, _now, 0m);

        CustomerPaymentFifoPlanner.PlanSinglePayment(zeroPay, new[] { paidInv }).Should().BeEmpty();
    }

    [Fact]
    public void AccountPayment_And_Allocation_RejectAmountsExceedingNumeric18_2()
    {
        var tooLarge = CustomerAccountPayment.MaxAmount + 0.01m;

        var payAct = () => CustomerAccountPayment.Create(
            _tenantId, _customerId, _shopAId, tooLarge, PaymentMode.Cash, _today, _userId, createdAt: _now);
        payAct.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_payment_amount");

        var allocAct = () => CustomerPaymentAllocation.Create(
            _tenantId, _customerId, Guid.NewGuid(), Guid.NewGuid(), _shopAId, _shopBId,
            Guid.NewGuid(), tooLarge, CustomerPaymentAllocationType.Manual, _today, _userId, createdAt: _now);
        allocAct.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_allocation_amount");
    }

    [Fact]
    public void AllocationReversal_Create_CopiesAllocationMetadataAndNormalizesReason()
    {
        var alloc = CustomerPaymentAllocation.Create(
            _tenantId, _customerId, Guid.NewGuid(), Guid.NewGuid(), _shopAId, _shopBId,
            Guid.NewGuid(), 450m, CustomerPaymentAllocationType.Manual, _today, _userId, createdAt: _now);

        var reversal = CustomerPaymentAllocationReversal.Create(alloc, _today, "  Invoice voided  ", _userId, _now);

        reversal.CustomerPaymentAllocationId.Should().Be(alloc.Id);
        reversal.CustomerAccountPaymentId.Should().Be(alloc.CustomerAccountPaymentId);
        reversal.SaleId.Should().Be(alloc.SaleId);
        reversal.SourceBranchId.Should().Be(_shopAId);
        reversal.TargetBranchId.Should().Be(_shopBId);
        reversal.Amount.Should().Be(450m);
        reversal.Reason.Should().Be("Invoice voided");
    }
}
