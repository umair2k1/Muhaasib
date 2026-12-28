using FluentValidation;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales.RecordPayment;

public class RecordPaymentValidator : AbstractValidator<RecordPaymentCommand>
{
    public RecordPaymentValidator()
    {
        RuleFor(x => x.SaleId).NotEmpty().WithMessage("SaleId is required.");
        RuleFor(x => x.Amount).GreaterThan(0).WithMessage("Payment amount must be greater than zero.");
        RuleFor(x => x.PaymentMode)
            .Must(m => !string.IsNullOrWhiteSpace(m)
                && PaymentMode.TenderModes.Contains(m.Trim()))
            .WithErrorCode("invalid_payment_mode")
            .WithMessage("Invalid payment mode. Credit and SavingsRedemption cannot be used to record a payment against a sale.");
    }
}
