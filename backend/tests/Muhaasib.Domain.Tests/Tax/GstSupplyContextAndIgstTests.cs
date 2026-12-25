using FluentAssertions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Tax;

namespace Muhaasib.Domain.Tests.Tax;

public class GstSupplyContextAndIgstTests
{
    [Theory]
    [InlineData("29ABCDE1234F1Z5", "29XYZAB5678C1Z9", null, "29", false)]
    [InlineData("29ABCDE1234F1Z5", "27XYZAB5678C1Z9", null, "27", true)]
    [InlineData("29ABCDE1234F1Z5", null, "27", "27", true)]
    [InlineData("29ABCDE1234F1Z5", null, "29", "29", false)]
    [InlineData("29ABCDE1234F1Z5", null, null, "29", false)]
    [InlineData(null, "27XYZAB5678C1Z9", null, "27", false)]
    [InlineData(null, null, null, null, false)]
    public void Resolve_DeterminesPlaceOfSupplyAndInterState(
        string? branchGstin,
        string? customerGstin,
        string? explicitPos,
        string? expectedPos,
        bool expectedInterState)
    {
        var (pos, isInterState) = GstSupplyContext.Resolve(branchGstin, customerGstin, explicitPos);

        pos.Should().Be(expectedPos);
        isInterState.Should().Be(expectedInterState);
    }

    [Theory]
    [InlineData("00")]
    [InlineData("39")]
    [InlineData("98")]
    [InlineData("AA")]
    [InlineData("2")]
    public void NormalizeStateCode_RejectsInvalidCode(string invalidCode)
    {
        var act = () => GstSupplyContext.NormalizeStateCode(invalidCode);
        act.Should().ThrowExactly<DomainValidationException>()
            .Which.Code.Should().Be("invalid_state_code");
    }

    [Fact]
    public void StandardGst_InterState_AssignsFullTaxToIgst()
    {
        var tax = TaxEngine.StandardGst(1180m, 18m, isInterState: true);

        tax.Taxable.Should().Be(1000.00m);
        tax.Cgst.Should().Be(0m);
        tax.Sgst.Should().Be(0m);
        tax.Igst.Should().Be(180.00m);
        tax.TotalGst.Should().Be(180.00m);
    }

    [Fact]
    public void StandardGst_InterState_OddPaise_ReconcilesExactly()
    {
        var tax = TaxEngine.StandardGst(1250m, 12m, isInterState: true);

        tax.Taxable.Should().Be(1116.07m);
        tax.Cgst.Should().Be(0m);
        tax.Sgst.Should().Be(0m);
        tax.Igst.Should().Be(133.93m);
        (tax.Taxable + tax.TotalGst).Should().Be(1250m);
    }

    [Fact]
    public void Exempt_ReturnsFullAmountAsTaxableAndZeroTaxes()
    {
        var tax = TaxEngine.Exempt(450.556m);

        tax.Taxable.Should().Be(450.56m);
        tax.Cgst.Should().Be(0m);
        tax.Sgst.Should().Be(0m);
        tax.Igst.Should().Be(0m);
        tax.TotalGst.Should().Be(0m);
    }

    [Fact]
    public void DiscountEngine_ProportionalDiscount_ScalesAndReconcilesIgst()
    {
        var before = new LineTax(1000m, 0m, 0m, 180m);
        var after = DiscountEngine.ApplyProportionalDiscount(before, subtotal: 1180m, discount: 118m, reconcileRemainder: true);

        after.Taxable.Should().Be(900.00m);
        after.Cgst.Should().Be(0m);
        after.Sgst.Should().Be(0m);
        after.Igst.Should().Be(162.00m);
        (after.Taxable + after.TotalGst).Should().Be(1062.00m);
    }

    [Fact]
    public void DiscountEngine_ProportionalDiscount_IgstRemainderReconcilesToGrandTotal()
    {
        var before = TaxEngine.StandardGst(999.99m, 18m, isInterState: true);
        var after = DiscountEngine.ApplyProportionalDiscount(before, subtotal: 999.99m, discount: 33.33m, reconcileRemainder: true);

        after.Cgst.Should().Be(0m);
        after.Sgst.Should().Be(0m);
        after.Igst.Should().BeGreaterThan(0m);
        (after.Taxable + after.TotalGst).Should().Be(966.66m);
    }
}
