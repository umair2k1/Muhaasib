using FluentAssertions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Domain.Tests.Sales;

public class SalesIssue38DomainTests
{
    [Theory]
    [InlineData("debitcard", PaymentMode.DebitCard)]
    [InlineData("DebitCard", PaymentMode.DebitCard)]
    [InlineData("CREDITCARD", PaymentMode.CreditCard)]
    [InlineData("CreditCard", PaymentMode.CreditCard)]
    [InlineData("card", PaymentMode.Card)]
    [InlineData("cash", PaymentMode.Cash)]
    [InlineData("upi", PaymentMode.UPI)]
    [InlineData("credit", PaymentMode.Credit)]
    public void PaymentMode_Normalize_SupportsDebitAndCreditCardsAndLegacyCard(string input, string expected)
    {
        PaymentMode.All.Contains(input).Should().BeTrue();
        PaymentMode.Normalize(input).Should().Be(expected);
    }

    [Fact]
    public void PaymentMode_SavingsRedemption_AcceptedAndNormalized()
    {
        PaymentMode.SavingsRedemption.Should().Be("SavingsRedemption");
        PaymentMode.All.Contains(PaymentMode.SavingsRedemption).Should().BeTrue();
        PaymentMode.Normalize("savingsredemption").Should().Be(PaymentMode.SavingsRedemption);
    }

    [Fact]
    public void CustomerPayment_Create_NormalizesDebitAndCreditCard()
    {
        var debit = CustomerPayment.Create(
            Guid.NewGuid(), Guid.NewGuid(), 500m, "debitcard", new DateOnly(2026, 12, 18), Guid.NewGuid());
        var credit = CustomerPayment.Create(
            Guid.NewGuid(), Guid.NewGuid(), 700m, "CREDITCARD", new DateOnly(2026, 12, 18), Guid.NewGuid());

        debit.PaymentMode.Should().Be(PaymentMode.DebitCard);
        credit.PaymentMode.Should().Be(PaymentMode.CreditCard);
    }

    [Fact]
    public void SaleItem_Create_PreservesListPriceAndLineDiscountSnapshot()
    {
        var item = SaleItem.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "Pressure Cooker 5L", "Cookware", qty: 2,
            pricePerUnit: 900m, purchasePriceSnapshot: 600m, hsnSnapshot: "7323",
            isGift: false, taxable: 1525.42m, cgst: 137.29m, sgst: 137.29m, imei: null,
            listPricePerUnit: 1000m, discountAmount: 200m, discountPercent: 10m);

        item.ListPricePerUnit.Should().Be(1000m);
        item.PricePerUnit.Should().Be(900m);
        item.DiscountAmount.Should().Be(200m);
        item.DiscountPercent.Should().Be(10m);
    }

    [Fact]
    public void SaleExchange_Create_ComputesDirectionAndEnforcesInvariants()
    {
        var payable = SaleExchange.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            returnAmount: 1000m, replacementAmount: 1500m,
            settlementAmount: 500m, settlementPaymentMode: "debitcard",
            reason: "Upgrade model", createdBy: Guid.NewGuid());

        payable.NetDifference.Should().Be(500m);
        payable.Direction.Should().Be(ExchangeDirection.CustomerPayable);
        payable.SettlementPaymentMode.Should().Be(PaymentMode.DebitCard);

        var refundable = SaleExchange.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            returnAmount: 1500m, replacementAmount: 1000m,
            settlementAmount: 500m, settlementPaymentMode: "Cash",
            reason: "Downgrade model", createdBy: Guid.NewGuid());

        refundable.NetDifference.Should().Be(-500m);
        refundable.Direction.Should().Be(ExchangeDirection.CustomerRefundable);

        var even = SaleExchange.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            returnAmount: 1000m, replacementAmount: 1000m,
            settlementAmount: 0m, settlementPaymentMode: null,
            reason: "Color swap", createdBy: Guid.NewGuid());

        even.NetDifference.Should().Be(0m);
        even.Direction.Should().Be(ExchangeDirection.Even);
    }

    [Fact]
    public void SaleExchange_Create_RejectsExcessSettlementOrEvenSettlement()
    {
        Action excess = () => SaleExchange.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            returnAmount: 1000m, replacementAmount: 1500m,
            settlementAmount: 600m, settlementPaymentMode: "Cash",
            reason: "Too much", createdBy: Guid.NewGuid());
        excess.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("settlement_exceeds_difference");

        Action evenWithSettlement = () => SaleExchange.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            returnAmount: 1000m, replacementAmount: 1000m,
            settlementAmount: 10m, settlementPaymentMode: "Cash",
            reason: "Invalid", createdBy: Guid.NewGuid());
        evenWithSettlement.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("settlement_not_required");
    }

    [Fact]
    public void SaleExchange_Create_PreservesMixedSettlementClassification()
    {
        var mixed = SaleExchange.Create(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            returnAmount: 1000m, replacementAmount: 1500m,
            settlementAmount: 500m, settlementPaymentMode: "mixed",
            reason: "Upgrade with split tender", createdBy: Guid.NewGuid());

        mixed.SettlementPaymentMode.Should().Be("Mixed");
        PaymentMode.All.Contains("Mixed").Should().BeFalse();
    }

    [Fact]
    public void Sale_ApplyExchangeCredit_ReducesCollectibleBalanceAndBlocksOverpayment()
    {
        var sale = Sale.CreateTaxInvoice(
            Guid.NewGuid(), Guid.NewGuid(), "INV-1",
            new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero),
            Guid.NewGuid(), "Customer", null,
            1271.19m, 114.41m, 114.40m, 1500m, 0m, 0m,
            null, null, null, Guid.NewGuid());

        sale.ApplyExchangeCredit(1000m);
        sale.ApplyPayment(500m);
        sale.ExchangeCreditApplied.Should().Be(1000m);
        sale.AmountPaid.Should().Be(500m);

        Action overpay = () => sale.ApplyPayment(1m);
        overpay.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("payment_exceeds_balance");
    }
}
