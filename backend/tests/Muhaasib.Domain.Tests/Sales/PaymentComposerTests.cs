using FluentAssertions;
using Muhaasib.Application.Sales.Checkout;
using Muhaasib.Application.Sales.ConvertEstimate;
using Muhaasib.Application.Sales.RecordPayment;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Domain.Tests.Sales;

public class PaymentComposerTests
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _saleId = Guid.NewGuid();
    private readonly Guid _receivedBy = Guid.NewGuid();

    [Fact]
    public void Compose_TwoPayments_ReturnsCorrectEntitiesAndSum()
    {
        var requested = new List<CheckoutPayment>
        {
            new CheckoutPayment(PaymentMode.Cash, 3000m),
            new CheckoutPayment(PaymentMode.UPI, 2000m)
        };
        var date = DateOnly.FromDateTime(DateTime.UtcNow);

        var (payments, totalPaid) = PaymentComposer.Compose(
            _tenantId, _saleId, requested, date, _receivedBy);

        totalPaid.Should().Be(5000m);
        payments.Should().HaveCount(2);

        payments[0].PaymentMode.Should().Be(PaymentMode.Cash);
        payments[0].Amount.Should().Be(3000m);
        payments[0].SaleId.Should().Be(_saleId);
        payments[0].TenantId.Should().Be(_tenantId);

        payments[1].PaymentMode.Should().Be(PaymentMode.UPI);
        payments[1].Amount.Should().Be(2000m);
        payments[1].SaleId.Should().Be(_saleId);
        payments[1].TenantId.Should().Be(_tenantId);
    }

    [Fact]
    public void Compose_EmptyPayments_ReturnsZeroTotalAndEmptyList()
    {
        var requested = new List<CheckoutPayment>();
        var date = new DateOnly(2026, 12, 28);

        var (payments, totalPaid) = PaymentComposer.Compose(
            _tenantId, _saleId, requested, date, _receivedBy);

        totalPaid.Should().Be(0m);
        payments.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Credit")]
    [InlineData("credit")]
    public void Compose_RejectsCreditAsPaidTender(string mode)
    {
        var requested = new List<CheckoutPayment> { new(mode, 100m) };
        var act = () => PaymentComposer.Compose(
            _tenantId, _saleId, requested, new DateOnly(2026, 12, 28), _receivedBy);

        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_payment_mode");
    }

    [Fact]
    public void CheckoutValidator_RejectsCredit_AllowsSavingsRedemptionAndCash()
    {
        var validator = new CheckoutValidator();
        var line = new CheckoutCartLine(Guid.NewGuid(), 1m, null, false, null);

        var creditResult = validator.Validate(new CheckoutCommand(
            new[] { line }, null, "Walk-in", 0m, InvoiceType.TaxInvoice,
            new[] { new CheckoutPayment(PaymentMode.Credit, 100m) }, null));
        creditResult.IsValid.Should().BeFalse();

        var savingsResult = validator.Validate(new CheckoutCommand(
            new[] { line }, Guid.NewGuid(), null, 0m, InvoiceType.TaxInvoice,
            new[] { new CheckoutPayment(PaymentMode.SavingsRedemption, 50m), new CheckoutPayment(PaymentMode.Cash, 50m) }, null));
        savingsResult.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("Credit")]
    [InlineData("SavingsRedemption")]
    public void RecordPaymentValidator_RejectsCreditAndSavingsRedemption(string invalidMode)
    {
        var validator = new RecordPaymentValidator();
        var result = validator.Validate(new RecordPaymentCommand(Guid.NewGuid(), 100m, invalidMode));
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.ErrorCode == "invalid_payment_mode");
    }

    [Fact]
    public void ConvertEstimateValidator_ValidatesPaymentsAndEstimateId()
    {
        var validator = new ConvertEstimateValidator();

        validator.Validate(new ConvertEstimateCommand(Guid.Empty, Array.Empty<CheckoutPayment>()))
            .IsValid.Should().BeFalse();
        validator.Validate(new ConvertEstimateCommand(Guid.NewGuid(), Array.Empty<CheckoutPayment>()))
            .IsValid.Should().BeTrue();
        validator.Validate(new ConvertEstimateCommand(Guid.NewGuid(), new[] { new CheckoutPayment(PaymentMode.Cash, 100m) }))
            .IsValid.Should().BeTrue();
        validator.Validate(new ConvertEstimateCommand(Guid.NewGuid(), new[] { new CheckoutPayment(PaymentMode.Credit, 100m) }))
            .IsValid.Should().BeFalse();
        validator.Validate(new ConvertEstimateCommand(Guid.NewGuid(), new[] { new CheckoutPayment(PaymentMode.SavingsRedemption, 100m) }))
            .IsValid.Should().BeFalse();
        validator.Validate(new ConvertEstimateCommand(Guid.NewGuid(), new[] { new CheckoutPayment(PaymentMode.Cash, 0m) }))
            .IsValid.Should().BeFalse();
    }
}
