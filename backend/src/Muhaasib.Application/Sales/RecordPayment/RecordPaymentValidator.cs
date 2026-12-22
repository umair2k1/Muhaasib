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
                && PaymentMode.All.Contains(m.Trim())
                && !string.Equals(PaymentMode.Normalize(m), PaymentMode.SavingsRedemption, StringComparison.OrdinalIgnoreCase))
            .WithMessage("Invalid payment mode. SavingsRedemption is only supported at POS checkout.");
    }
}
