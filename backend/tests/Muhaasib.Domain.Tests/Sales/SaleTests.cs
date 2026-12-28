using FluentAssertions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Domain.Tests.Sales;

public class SaleTests
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();

    [Fact]
    public void CreateTaxInvoice_ShouldHaveCorrectTypeAndActiveStatus()
    {
        var sale = Sale.CreateTaxInvoice(
            _tenantId, _branchId, "INV-001", DateTimeOffset.UtcNow,
            customerId: null, customerName: "Rajesh", customerGstin: null,
            totalTaxable: 1000m, totalCgst: 90m, totalSgst: 90m,
            grandTotal: 1180m, discount: 0m, amountPaid: 500m,
            paymentMode: PaymentMode.UPI, giftDetailsJson: null,
            description: "Test Sale", createdBy: _userId);

        sale.InvoiceType.Should().Be(InvoiceType.TaxInvoice);
        sale.Status.Should().Be(SaleStatus.Active);
        sale.InvoiceNumber.Should().Be("INV-001");
        sale.AmountPaid.Should().Be(500m);
        sale.GrandTotal.Should().Be(1180m);
        sale.Items.Should().BeEmpty();
    }

    [Fact]
    public void CreateEstimate_ShouldHaveCorrectTypeAndActiveStatus()
    {
        var sale = Sale.CreateEstimate(
            _tenantId, _branchId, "EST-001", DateTimeOffset.UtcNow,
            customerId: null, customerName: "Anita", customerGstin: null,
            totalTaxable: 2000m, totalCgst: 180m, totalSgst: 180m,
            grandTotal: 2360m, discount: 0m, amountPaid: 0m,
            paymentMode: null, giftDetailsJson: null,
            description: "Test Estimate", createdBy: _userId);

        sale.InvoiceType.Should().Be(InvoiceType.Estimate);
        sale.Status.Should().Be(SaleStatus.Active);
        sale.InvoiceNumber.Should().Be("EST-001");
    }

    [Fact]
    public void AddItem_ShouldAccumulateItems()
    {
        var sale = Sale.CreateTaxInvoice(
            _tenantId, _branchId, "INV-002", DateTimeOffset.UtcNow,
            customerId: null, customerName: null, customerGstin: null,
            totalTaxable: 1000m, totalCgst: 90m, totalSgst: 90m,
            grandTotal: 1180m, discount: 0m, amountPaid: 0m,
            paymentMode: null, giftDetailsJson: null,
            description: null, createdBy: _userId);

        var item1 = SaleItem.Create(
            _tenantId, sale.Id, productId: Guid.NewGuid(), itemName: "Steel Frypan",
            category: "Cookware", qty: 2, pricePerUnit: 500m, purchasePriceSnapshot: 200m,
            hsnSnapshot: "73239390", isGift: false,
            taxable: 847.46m, cgst: 76.27m, sgst: 76.27m, imei: null);

        sale.AddItem(item1);

        sale.Items.Should().HaveCount(1);
        sale.Items[0].Should().BeSameAs(item1);
    }

    [Fact]
    public void MarkVoided_WhenActive_ShouldSucceed()
    {
        var sale = Sale.CreateTaxInvoice(
            _tenantId, _branchId, "INV-003", DateTimeOffset.UtcNow,
            customerId: null, customerName: null, customerGstin: null,
            totalTaxable: 1000m, totalCgst: 90m, totalSgst: 90m,
            grandTotal: 1180m, discount: 0m, amountPaid: 0m,
            paymentMode: null, giftDetailsJson: null,
            description: null, createdBy: _userId);

        sale.MarkVoided();
        sale.Status.Should().Be(SaleStatus.Voided);

        var act = () => sale.MarkVoided();
        act.Should().Throw<DomainValidationException>()
            .WithMessage("*Cannot void sale with status 'Voided'*");
    }

    [Fact]
    public void MarkRefunded_WhenActive_ShouldSucceed()
    {
        var sale = Sale.CreateTaxInvoice(
            _tenantId, _branchId, "INV-004", DateTimeOffset.UtcNow,
            customerId: null, customerName: null, customerGstin: null,
            totalTaxable: 1000m, totalCgst: 90m, totalSgst: 90m,
            grandTotal: 1180m, discount: 0m, amountPaid: 0m,
            paymentMode: null, giftDetailsJson: null,
            description: null, createdBy: _userId);

        sale.MarkRefunded();
        sale.Status.Should().Be(SaleStatus.Refunded);

        var act = () => sale.MarkRefunded();
        act.Should().Throw<DomainValidationException>()
            .WithMessage("*Cannot refund sale with status 'Refunded'*");
    }

    [Fact]
    public void ApplyPayment_BeyondGrandTotal_ShouldThrowPaymentExceedsBalance()
    {
        var sale = Sale.CreateTaxInvoice(
            _tenantId, _branchId, "INV-005", DateTimeOffset.UtcNow,
            customerId: null, customerName: null, customerGstin: null,
            totalTaxable: 1000m, totalCgst: 90m, totalSgst: 90m,
            grandTotal: 1180m, discount: 0m, amountPaid: 1000m,
            paymentMode: PaymentMode.Cash, giftDetailsJson: null,
            description: null, createdBy: _userId);

        var act = () => sale.ApplyPayment(200m);
        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("payment_exceeds_balance");
    }

    [Fact]
    public void ApplyPayment_UpToGrandTotal_ShouldSucceed()
    {
        var sale = Sale.CreateTaxInvoice(
            _tenantId, _branchId, "INV-006", new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero),
            customerId: null, customerName: null, customerGstin: null,
            totalTaxable: 1000m, totalCgst: 90m, totalSgst: 90m,
            grandTotal: 1180m, discount: 0m, amountPaid: 1000m,
            paymentMode: PaymentMode.Cash, giftDetailsJson: null,
            description: null, createdBy: _userId);

        sale.ApplyPayment(180m);
        sale.AmountPaid.Should().Be(1180m);
    }

    [Fact]
    public void CreateTaxInvoice_RejectsNegativeMonetaryFields()
    {
        var saleDate = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
        var act = () => Sale.CreateTaxInvoice(
            _tenantId, _branchId, "INV-NEG", saleDate,
            null, null, null,
            totalTaxable: -1m, totalCgst: 0m, totalSgst: 0m,
            grandTotal: 0m, discount: 0m, amountPaid: 0m,
            null, null, null, _userId);

        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_sale_amount");
    }

    [Fact]
    public void ApplyPayment_And_ApplyExchangeCredit_RejectNonActiveSale()
    {
        var saleDate = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
        var voided = Sale.CreateTaxInvoice(
            _tenantId, _branchId, "INV-V", saleDate,
            null, null, null, 100m, 9m, 9m, 118m, 0m, 0m,
            null, null, null, _userId);
        voided.MarkVoided();

        var payAct = () => voided.ApplyPayment(10m);
        payAct.Should().Throw<DomainValidationException>().Which.Code.Should().Be("sale_not_active");

        var exAct = () => voided.ApplyExchangeCredit(10m);
        exAct.Should().Throw<DomainValidationException>().Which.Code.Should().Be("sale_not_active");
    }
}
