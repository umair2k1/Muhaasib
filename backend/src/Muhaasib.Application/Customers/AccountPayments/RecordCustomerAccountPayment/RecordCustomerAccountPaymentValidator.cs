using FluentValidation;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Customers.AccountPayments.RecordCustomerAccountPayment;

public class RecordCustomerAccountPaymentValidator : AbstractValidator<RecordCustomerAccountPaymentCommand>
{
    public RecordCustomerAccountPaymentValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty().WithMessage("CustomerId is required.");
        RuleFor(x => x.BranchId)
            .Must(b => !b.HasValue || b.Value != Guid.Empty)
            .WithMessage("BranchId must be a non-empty UUID when specified.");
        RuleFor(x => x.FifoBranchId)
            .Must(b => !b.HasValue || b.Value != Guid.Empty)
            .WithMessage("FifoBranchId must be a non-empty UUID when specified.");
        RuleFor(x => x.Amount)
            .GreaterThan(0m).WithMessage("Payment amount must be greater than zero.")
            .LessThanOrEqualTo(CustomerAccountPayment.MaxAmount).WithMessage($"Payment amount must not exceed {CustomerAccountPayment.MaxAmount:F2}.")
            .Must(a => decimal.Round(a, 2) == a).WithMessage("Payment amount must have at most 2 decimal places.");

        RuleFor(x => x.PaymentMode)
            .NotEmpty().WithMessage("PaymentMode is required.")
            .Must(m => m is not null && PaymentMode.All.Contains(m.Trim()) &&
                       !string.Equals(PaymentMode.Normalize(m), PaymentMode.Credit, StringComparison.OrdinalIgnoreCase) &&
                       !string.Equals(PaymentMode.Normalize(m), PaymentMode.SavingsRedemption, StringComparison.OrdinalIgnoreCase))
            .WithMessage("PaymentMode must be a valid non-Credit, non-SavingsRedemption payment mode (Cash, UPI, DebitCard, CreditCard, Card).");

        RuleFor(x => x.Reference)
            .MaximumLength(CustomerAccountPayment.MaxReferenceLength)
            .Must(v => v is null || !Customer.ContainsInvalidCharacters(v))
            .WithMessage("Payment reference is invalid or exceeds maximum length.");

        RuleFor(x => x.Notes)
            .MaximumLength(CustomerAccountPayment.MaxNotesLength)
            .Must(v => v is null || !Customer.ContainsInvalidCharacters(v))
            .WithMessage("Payment notes are invalid or exceed maximum length.");

        RuleFor(x => x)
            .Must(x => !(x.AutoAllocateFifo && x.Allocations is { Count: > 0 }))
            .WithMessage("Specify either manual Allocations or AutoAllocateFifo, not both.")
            .WithErrorCode("allocation_mode_conflict");

        RuleForEach(x => x.Allocations)
            .ChildRules(line =>
            {
                line.RuleFor(l => l.SaleId).NotEmpty().WithMessage("SaleId is required for each allocation.");
                line.RuleFor(l => l.Amount)
                    .GreaterThan(0m).WithMessage("Allocation amount must be greater than zero.")
                    .LessThanOrEqualTo(CustomerAccountPayment.MaxAmount).WithMessage($"Allocation amount must not exceed {CustomerAccountPayment.MaxAmount:F2}.")
                    .Must(a => decimal.Round(a, 2) == a).WithMessage("Allocation amount must have at most 2 decimal places.");
            })
            .When(x => x.Allocations is { Count: > 0 });
    }
}
