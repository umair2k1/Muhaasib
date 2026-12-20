using FluentAssertions;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Domain.Tests.Customers;

public class PaymentReminderAndDueDateTests
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _customerId = Guid.NewGuid();
    private readonly Guid _saleId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly DateOnly _today = new(2026, 12, 20);
    private readonly DateTimeOffset _now = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void PaymentReminder_Create_NormalizesChannelNotesAndAttribution()
    {
        var reminder = PaymentReminder.Create(
            tenantId: _tenantId,
            customerId: _customerId,
            branchId: _branchId,
            saleId: _saleId,
            channel: "  whatsapp ",
            amountDueSnapshot: 1500.50m,
            dueDateSnapshot: _today.AddDays(-5),
            notes: "  Promised to pay Friday  ",
            sentByUserId: _userId,
            sentDate: _today,
            sentAt: _now,
            deviceId: "  dev-1 ",
            operationId: " op-1 ",
            idempotencyKey: " idem-1 ");

        reminder.Channel.Should().Be(PaymentReminderChannel.WhatsApp);
        reminder.AmountDueSnapshot.Should().Be(1500.50m);
        reminder.DueDateSnapshot.Should().Be(_today.AddDays(-5));
        reminder.Notes.Should().Be("Promised to pay Friday");
        reminder.DeviceId.Should().Be("dev-1");
        reminder.OperationId.Should().Be("op-1");
        reminder.IdempotencyKey.Should().Be("idem-1");
    }

    [Theory]
    [InlineData("sms", PaymentReminderChannel.Sms)]
    [InlineData("SMS", PaymentReminderChannel.Sms)]
    [InlineData("WhatsApp", PaymentReminderChannel.WhatsApp)]
    [InlineData("WHATSAPP", PaymentReminderChannel.WhatsApp)]
    public void PaymentReminderChannel_Normalize_AcceptsValidChannels(string input, string expected)
    {
        PaymentReminderChannel.Normalize(input).Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("EMAIL")]
    [InlineData("CALL")]
    public void PaymentReminder_Create_RejectsInvalidChannel(string? invalidChannel)
    {
        var act = () => PaymentReminder.Create(
            _tenantId, _customerId, _branchId, _saleId, invalidChannel!,
            100m, null, null, _userId, _today, _now);

        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_reminder_channel");
    }

    [Fact]
    public void PaymentReminder_Create_RejectsNegativeOrOverpreciseAmount()
    {
        var negAct = () => PaymentReminder.Create(
            _tenantId, _customerId, _branchId, null, PaymentReminderChannel.Sms,
            -1m, null, null, _userId, _today, _now);
        negAct.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_reminder_amount");

        var fracAct = () => PaymentReminder.Create(
            _tenantId, _customerId, _branchId, null, PaymentReminderChannel.Sms,
            10.123m, null, null, _userId, _today, _now);
        fracAct.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_reminder_amount");
    }

    [Fact]
    public void PaymentReminder_Create_RejectsTooLongOrNulNotes()
    {
        var longAct = () => PaymentReminder.Create(
            _tenantId, _customerId, _branchId, null, PaymentReminderChannel.WhatsApp,
            100m, null, new string('a', PaymentReminder.MaxNotesLength + 1), _userId, _today, _now);
        longAct.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_reminder_notes");

        var nulAct = () => PaymentReminder.Create(
            _tenantId, _customerId, _branchId, null, PaymentReminderChannel.WhatsApp,
            100m, null, "bad\0note", _userId, _today, _now);
        nulAct.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_reminder_notes");
    }

    [Fact]
    public void PaymentReminder_Create_BlankNotesNormalizesToNull()
    {
        var reminder = PaymentReminder.Create(
            _tenantId, _customerId, _branchId, null, PaymentReminderChannel.Sms,
            0m, null, "   ", _userId, _today, _now);

        reminder.Notes.Should().BeNull();
        reminder.AmountDueSnapshot.Should().Be(0m);
    }

    [Fact]
    public void PaymentReminder_Rehydrate_RejectsEmptyId()
    {
        var act = () => PaymentReminder.Rehydrate(
            Guid.Empty, _tenantId, _customerId, _branchId, null, PaymentReminderChannel.Sms,
            100m, null, null, _userId, _today, _now);

        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_reminder_id");
    }

    [Fact]
    public void Sale_SetDueDate_AllowsSettingUpdatingAndClearingOnActiveUnpaidCustomerTaxInvoice()
    {
        var sale = CreateSale(customerId: _customerId, grandTotal: 1000m, amountPaid: 200m);

        sale.SetDueDate(_today.AddDays(7));
        sale.DueDate.Should().Be(_today.AddDays(7));

        sale.SetDueDate(_today.AddDays(15));
        sale.DueDate.Should().Be(_today.AddDays(15));

        sale.SetDueDate(null);
        sale.DueDate.Should().BeNull();
    }

    [Fact]
    public void Sale_SetDueDate_RejectsEstimate()
    {
        var estimate = Sale.CreateEstimate(
            _tenantId, _branchId, "EST-1", _now, _customerId, "Ravi", null,
            1000m, 0m, 0m, 1000m, 0m, 0m, null, null, null, _userId, _now);

        var act = () => estimate.SetDueDate(_today.AddDays(7));
        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("due_date_requires_tax_invoice");
    }

    [Fact]
    public void Sale_SetDueDate_RejectsWalkInWithoutCustomer()
    {
        var sale = CreateSale(customerId: null, grandTotal: 1000m, amountPaid: 0m);

        var act = () => sale.SetDueDate(_today.AddDays(7));
        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("due_date_requires_customer");
    }

    [Fact]
    public void Sale_SetDueDate_RejectsFullyPaidOrVoidedSale()
    {
        var paidSale = CreateSale(customerId: _customerId, grandTotal: 1000m, amountPaid: 1000m);
        paidSale.Invoking(s => s.SetDueDate(_today.AddDays(7)))
            .Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("due_date_requires_unpaid_balance");

        var voidedSale = CreateSale(customerId: _customerId, grandTotal: 1000m, amountPaid: 0m);
        voidedSale.MarkVoided();
        voidedSale.Invoking(s => s.SetDueDate(_today.AddDays(7)))
            .Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("sale_not_active");

        // Clearing an existing due date remains allowed even after payment/void
        var cleared = CreateSale(customerId: _customerId, grandTotal: 1000m, amountPaid: 0m);
        cleared.SetDueDate(_today.AddDays(3));
        cleared.ApplyPayment(1000m);
        cleared.SetDueDate(null);
        cleared.DueDate.Should().BeNull();
    }

    private Sale CreateSale(Guid? customerId, decimal grandTotal, decimal amountPaid) =>
        Sale.CreateTaxInvoice(
            _tenantId, _branchId, "S01/26-27/0001", _now, customerId, "Ravi", null,
            grandTotal, 0m, 0m, grandTotal, 0m, amountPaid, null, null, null, _userId, _now);
}
