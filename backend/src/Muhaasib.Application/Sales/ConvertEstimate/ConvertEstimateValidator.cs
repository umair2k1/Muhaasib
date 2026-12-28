using FluentValidation;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales.ConvertEstimate;

public class ConvertEstimateValidator : AbstractValidator<ConvertEstimateCommand>
{
    public ConvertEstimateValidator()
    {
        RuleFor(x => x.EstimateId)
            .NotEmpty()
            .WithMessage("EstimateId is required.");

        RuleFor(x => x.Payments)
            .NotNull();

        RuleForEach(x => x.Payments).ChildRules(p =>
        {
            p.RuleFor(x => x.Amount)
                .GreaterThan(0m)
                .WithErrorCode("invalid_payment_amount")
                .WithMessage("Payment amount must be greater than zero.");

            p.RuleFor(x => x.PaymentMode)
                .Must(m => !string.IsNullOrWhiteSpace(m) && PaymentMode.TenderModes.Contains(m.Trim()))
                .WithErrorCode("invalid_payment_mode")
                .WithMessage("PaymentMode must be a valid tender mode (Cash, UPI, DebitCard, CreditCard, or Card). Credit and SavingsRedemption are not allowed on estimate conversion.");
        });
    }
}
