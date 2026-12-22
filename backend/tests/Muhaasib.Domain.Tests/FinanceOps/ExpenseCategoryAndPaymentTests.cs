using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;

namespace Muhaasib.Domain.Tests.FinanceOps;

public class ExpenseCategoryAndPaymentTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid BranchId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly DateOnly Today = new(2026, 12, 22);

    [Fact]
    public void ExpenseCategory_CreateRenameDeactivateActivate_EnforcesInvariants()
    {
        var category = ExpenseCategory.Create(TenantId, "  Shop Maintenance  ");
        Assert.Equal("Shop Maintenance", category.Name);
        Assert.True(category.IsActive);

        category.Deactivate();
        Assert.False(category.IsActive);

        category.Rename("Store Repairs");
        Assert.Equal("Store Repairs", category.Name);

        category.Activate();
        Assert.True(category.IsActive);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Bad\0Name")]
    [InlineData("Bad\nName")]
    public void ExpenseCategory_InvalidName_ThrowsInvalidExpenseCategory(string badName)
    {
        var ex = Assert.Throws<DomainValidationException>(() => ExpenseCategory.Create(TenantId, badName));
        Assert.Equal("invalid_expense_category", ex.Code);
    }

    [Fact]
    public void ExpenseCategory_TooLongName_ThrowsInvalidExpenseCategory()
    {
        var longName = new string('A', ExpenseCategory.MaxNameLength + 1);
        var ex = Assert.Throws<DomainValidationException>(() => ExpenseCategory.Create(TenantId, longName));
        Assert.Equal("invalid_expense_category", ex.Code);
    }

    [Theory]
    [InlineData("cash", "Cash")]
    [InlineData("upi", "UPI")]
    [InlineData("banktransfer", "BankTransfer")]
    [InlineData("CHEQUE", "Cheque")]
    public void Expense_ValidPaymentModes_Normalized(string raw, string expected)
    {
        var accountId = Guid.NewGuid();
        var expense = Expense.Create(
            TenantId, BranchId, "Utility bill", 1000m, "Utilities", Today, null, UserId,
            categoryId: Guid.NewGuid(), paymentMode: raw, paymentAccountId: accountId);

        Assert.Equal(expected, expense.PaymentMode);
        Assert.Equal(accountId, expense.PaymentAccountId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Credit")]
    [InlineData("Crypto")]
    public void Expense_InvalidPaymentMode_ThrowsInvalidPaymentMode(string? mode)
    {
        var ex = Assert.Throws<DomainValidationException>(() =>
            Expense.Create(TenantId, BranchId, "Utility bill", 1000m, "Utilities", Today, null, UserId, paymentMode: mode));
        Assert.Equal("invalid_payment_mode", ex.Code);
    }

    [Fact]
    public void Expense_EmptyPaymentAccountIdOrCategoryId_Throws()
    {
        var ex1 = Assert.Throws<DomainValidationException>(() =>
            Expense.Create(TenantId, BranchId, "Utility bill", 1000m, "Utilities", Today, null, UserId, paymentAccountId: Guid.Empty));
        Assert.Equal("invalid_payment_account_id", ex1.Code);

        var ex2 = Assert.Throws<DomainValidationException>(() =>
            Expense.Create(TenantId, BranchId, "Utility bill", 1000m, "Utilities", Today, null, UserId, categoryId: Guid.Empty));
        Assert.Equal("invalid_expense_category", ex2.Code);
    }
}
