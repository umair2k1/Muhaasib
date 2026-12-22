using FluentValidation;
using Muhaasib.Domain.FinanceOps;

namespace Muhaasib.Application.FinanceOps.Expenses.CreateExpense;

public class CreateExpenseValidator : AbstractValidator<CreateExpenseCommand>
{
    public CreateExpenseValidator()
    {
        RuleFor(x => x.Description)
            .NotEmpty().WithErrorCode("expense_description_required").WithMessage("expense_description_required");

        RuleFor(x => x.Amount)
            .GreaterThan(0).WithErrorCode("expense_invalid_amount").WithMessage("expense_invalid_amount");

        RuleFor(x => x)
            .Must(x => !string.IsNullOrWhiteSpace(x.Category) || x.CategoryId.HasValue)
            .WithErrorCode("expense_category_required").WithMessage("expense_category_required");

        RuleFor(x => x.CategoryId)
            .Must(id => !id.HasValue || id.Value != Guid.Empty)
            .WithErrorCode("invalid_expense_category").WithMessage("invalid_expense_category");

        RuleFor(x => x.ExpenseDate)
            .Must(d => d != default).WithErrorCode("expense_date_required").WithMessage("expense_date_required");

        RuleFor(x => x.PaymentMode)
            .Must(mode => !string.IsNullOrWhiteSpace(mode) && ExpensePaymentMode.IsValid(mode))
            .WithErrorCode("invalid_payment_mode").WithMessage("invalid_payment_mode");

        RuleFor(x => x.PaymentAccountId)
            .Must(id => !id.HasValue || id.Value != Guid.Empty)
            .WithErrorCode("invalid_payment_account_id").WithMessage("invalid_payment_account_id");
    }
}
