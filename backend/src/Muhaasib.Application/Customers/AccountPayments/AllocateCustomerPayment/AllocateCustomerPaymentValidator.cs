using FluentValidation;
using Muhaasib.Domain.Customers;

namespace Muhaasib.Application.Customers.AccountPayments.AllocateCustomerPayment;

public class AllocateCustomerPaymentValidator : AbstractValidator<AllocateCustomerPaymentCommand>
{
    public AllocateCustomerPaymentValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty().WithMessage("CustomerId is required.");
        RuleFor(x => x.PaymentId).NotEmpty().WithMessage("PaymentId is required.");
        RuleFor(x => x.Allocations)
            .NotNull().WithMessage("Allocations list is required.")
            .Must(a => a is { Count: > 0 }).WithMessage("At least one allocation line is required.");

        RuleForEach(x => x.Allocations).ChildRules(line =>
        {
            line.RuleFor(l => l.SaleId).NotEmpty().WithMessage("SaleId is required for each allocation.");
            line.RuleFor(l => l.Amount)
                .GreaterThan(0m).WithMessage("Allocation amount must be greater than zero.")
                .LessThanOrEqualTo(CustomerAccountPayment.MaxAmount).WithMessage($"Allocation amount must not exceed {CustomerAccountPayment.MaxAmount:F2}.")
                .Must(a => decimal.Round(a, 2) == a).WithMessage("Allocation amount must have at most 2 decimal places.");
        });

        RuleFor(x => x.Notes)
            .MaximumLength(CustomerPaymentAllocation.MaxNotesLength)
            .Must(v => v is null || !Customer.ContainsInvalidCharacters(v))
            .WithMessage("Allocation notes are invalid or exceed maximum length.");
    }
}
