using FluentAssertions;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Domain.Tests.Customers;

public class CreditLimitBreachModeTests
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _customerId = Guid.NewGuid();

    [Theory]
    [InlineData("WARN_ONLY", CreditLimitBreachMode.WarnOnly)]
    [InlineData("  warn_only  ", CreditLimitBreachMode.WarnOnly)]
    [InlineData("REQUIRE_OWNER_APPROVAL", CreditLimitBreachMode.RequireOwnerApproval)]
    [InlineData("require_owner_approval", CreditLimitBreachMode.RequireOwnerApproval)]
    [InlineData("HARD_BLOCK", CreditLimitBreachMode.HardBlock)]
    [InlineData("  Hard_Block ", CreditLimitBreachMode.HardBlock)]
    public void Normalize_ValidValues_ReturnsCanonicalUppercase(string input, string expected)
    {
        CreditLimitBreachMode.Normalize(input).Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ALLOW")]
    [InlineData("BLOCK")]
    [InlineData("WARN_ONLY\0")]
    public void Normalize_InvalidValues_ThrowsDomainValidationException(string input)
    {
        var act = () => CreditLimitBreachMode.Normalize(input);
        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_credit_limit_breach_mode");
    }

    [Fact]
    public void NormalizeOptional_NullOrWhitespace_ReturnsNull_AndValidNormalizes()
    {
        CreditLimitBreachMode.NormalizeOptional(null).Should().BeNull();
        CreditLimitBreachMode.NormalizeOptional("").Should().BeNull();
        CreditLimitBreachMode.NormalizeOptional("   ").Should().BeNull();
        CreditLimitBreachMode.NormalizeOptional(" hard_block ").Should().Be(CreditLimitBreachMode.HardBlock);

        var act = () => CreditLimitBreachMode.NormalizeOptional("INVALID");
        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_credit_limit_breach_mode");

        var actNullByte = () => CreditLimitBreachMode.NormalizeOptional("WARN\0ONLY");
        actNullByte.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_credit_limit_breach_mode");
    }

    [Fact]
    public void ResolveEffective_PrefersCustomerOverrideThenGlobalThenSpecDefault()
    {
        CreditLimitBreachMode.Default.Should().Be(CreditLimitBreachMode.RequireOwnerApproval);

        CreditLimitBreachMode.ResolveEffective(CreditLimitBreachMode.HardBlock, CreditLimitBreachMode.WarnOnly)
            .Should().Be(CreditLimitBreachMode.HardBlock);
        CreditLimitBreachMode.ResolveEffective(null, CreditLimitBreachMode.WarnOnly)
            .Should().Be(CreditLimitBreachMode.WarnOnly);
        CreditLimitBreachMode.ResolveEffective("   ", CreditLimitBreachMode.HardBlock)
            .Should().Be(CreditLimitBreachMode.HardBlock);
        CreditLimitBreachMode.ResolveEffective(null, null)
            .Should().Be(CreditLimitBreachMode.RequireOwnerApproval);
    }

    [Fact]
    public void Customer_CreditLimitBreachMode_CreateUpdatePreserveClearAndRehydrate()
    {
        var customer = Customer.Create(
            _tenantId, "Aarav", "9876543210", null,
            creditLimitBreachMode: " warn_only ");
        customer.CreditLimitBreachMode.Should().Be(CreditLimitBreachMode.WarnOnly);

        customer.UpdateProfile("Aarav New", "9876543211", null);
        customer.CreditLimitBreachMode.Should().Be(CreditLimitBreachMode.WarnOnly);

        customer.SetCreditLimitBreachMode("hard_block");
        customer.CreditLimitBreachMode.Should().Be(CreditLimitBreachMode.HardBlock);

        customer.SetCreditLimitBreachMode("   ");
        customer.CreditLimitBreachMode.Should().BeNull();

        var actInvalid = () => customer.SetCreditLimitBreachMode("NOPE");
        actInvalid.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_credit_limit_breach_mode");

        var now = DateTimeOffset.UtcNow;
        var legacy = Customer.Rehydrate(_customerId, _tenantId, "Legacy", null, null, 0m, 1000m, now);
        legacy.CreditLimitBreachMode.Should().BeNull();

        var withMode = Customer.Rehydrate(
            _customerId, _tenantId, "WithMode", null, null, 0m, 1000m, now,
            creditLimitBreachMode: "hard_block");
        withMode.CreditLimitBreachMode.Should().Be(CreditLimitBreachMode.HardBlock);
    }

    [Fact]
    public void Sale_AttachCreditLimitApproval_StoresApprovalId()
    {
        var sale = Sale.CreateTaxInvoice(
            _tenantId, Guid.NewGuid(), "INV-1", DateTimeOffset.UtcNow,
            _customerId, "Aarav", null, 100m, 9m, 9m, 118m, 0m, 0m,
            null, null, null, Guid.NewGuid(), DateTimeOffset.UtcNow);
        sale.CreditLimitApprovalRequestId.Should().BeNull();

        var approvalId = Guid.NewGuid();
        sale.AttachCreditLimitApproval(approvalId);
        sale.CreditLimitApprovalRequestId.Should().Be(approvalId);
    }
}
