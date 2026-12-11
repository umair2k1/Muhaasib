using FluentAssertions;
using Muhaasib.Domain.Common;

namespace Muhaasib.Domain.Tests.Common;

public class MoneyTests
{
    [Fact]
    public void Round2_HalfUp_AwayFromZero_Rounds_Up_When_Midpoint_Positive()
    {
        Money.Round2(10.005m).Should().Be(10.01m);
    }

    [Fact]
    public void Round2_BelowMidpoint_Rounds_Down_When_Positive()
    {
        Money.Round2(10.004m).Should().Be(10.00m);
    }

    [Fact]
    public void Round2_OddCent_Midpoint_Rounds_Up()
    {
        Money.Round2(10.015m).Should().Be(10.02m);
    }

    [Fact]
    public void Round2_Negative_HalfUp_AwayFromZero_Rounds_AwayFromZero()
    {
        Money.Round2(-10.005m).Should().Be(-10.01m);
    }

    [Fact]
    public void Round2_Zero_Returns_Zero()
    {
        Money.Round2(0m).Should().Be(0.00m);
    }

    [Fact]
    public void ValueObject_ArithmeticAndPaiseConversion_PreserveHalfUpRounding()
    {
        var a = Money.Of(100.125m);
        var b = Money.FromPaise(4995);

        a.Amount.Should().Be(100.13m);
        b.Amount.Should().Be(49.95m);
        (a + b).Amount.Should().Be(150.08m);
        (a - b).Amount.Should().Be(50.18m);
        (b * 3).ToPaise().Should().Be(14985);
        default(Money).Should().Be(Money.Zero);
        Money.Round4(12.34565m).Should().Be(12.3457m);
    }

    [Fact]
    public void NonNegative_ThrowsOnNegativeAmount()
    {
        var act = () => Money.NonNegative(-0.01m);
        act.Should().Throw<Muhaasib.Domain.Exceptions.DomainValidationException>()
            .Which.Code.Should().Be("invalid_amount");
    }
}
