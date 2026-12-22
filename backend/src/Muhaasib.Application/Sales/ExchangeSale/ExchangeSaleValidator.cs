using FluentValidation;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales.ExchangeSale;

public class ExchangeSaleValidator : AbstractValidator<ExchangeSaleCommand>
{
    public ExchangeSaleValidator()
    {
        RuleFor(x => x.OriginalSaleId).NotEmpty();
        RuleFor(x => x.ReturnSaleItemIds).NotEmpty().WithMessage("At least one original sale item must be selected for return.");
        RuleFor(x => x.ReplacementLines).NotEmpty().WithMessage("At least one replacement item is required for an exchange.");
        RuleFor(x => x.Reason)
            .NotEmpty()
            .MaximumLength(500)
            .Must(r => !r.Contains('\0')).WithMessage("Reason cannot contain NUL characters.");
        RuleFor(x => x.Description)
            .Must(d => d is null || !d.Contains('\0')).WithMessage("Description cannot contain NUL characters.");
        RuleFor(x => x.ReturnAmount).GreaterThan(0m).When(x => x.ReturnAmount.HasValue);
        RuleFor(x => x.ReplacementInvoiceDiscount).GreaterThanOrEqualTo(0m);
        RuleFor(x => x.RefundSettlementAmount).GreaterThanOrEqualTo(0m).When(x => x.RefundSettlementAmount.HasValue);
        RuleFor(x => x.RefundSettlementPaymentMode)
            .Must(m => string.IsNullOrWhiteSpace(m)
                || (PaymentMode.All.Contains(m.Trim())
                    && !string.Equals(m.Trim(), PaymentMode.Credit, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(m.Trim(), PaymentMode.SavingsRedemption, StringComparison.OrdinalIgnoreCase)))
            .WithMessage("Refund settlement payment mode must be a cash/digital tender mode (not Credit or SavingsRedemption).");

        RuleForEach(x => x.ReplacementLines).ChildRules(line =>
        {
            line.RuleFor(l => l.Qty).GreaterThan(0);
            line.RuleFor(l => l.OverridePricePerUnit).GreaterThanOrEqualTo(0).When(l => l.OverridePricePerUnit.HasValue);
            line.RuleFor(l => l.PriceTier)
                .Must(t => string.IsNullOrWhiteSpace(t) || PriceTier.All.Any(p => p.Equals(t.Trim(), StringComparison.OrdinalIgnoreCase)))
                .WithMessage("PriceTier must be Retail or Wholesale.");
            line.RuleFor(l => l.DiscountAmount).GreaterThanOrEqualTo(0m).When(l => l.DiscountAmount.HasValue);
            line.RuleFor(l => l.DiscountPercent)
                .InclusiveBetween(0m, 100m)
                .Must(p => !p.HasValue || decimal.Round(p.Value, 2) == p.Value)
                .WithMessage("DiscountPercent cannot have more than 2 decimal places.")
                .When(l => l.DiscountPercent.HasValue);
            line.RuleFor(l => l)
                .Must(l => !(l.DiscountAmount is > 0m && l.DiscountPercent is > 0m))
                .WithMessage("Specify either DiscountAmount or DiscountPercent per line, not both.");
        });

        RuleForEach(x => x.SettlementPayments).ChildRules(p =>
        {
            p.RuleFor(x => x.Amount).GreaterThan(0m);
            p.RuleFor(x => x.PaymentMode)
                .Must(m => PaymentMode.All.Contains(m?.Trim() ?? string.Empty)
                    && !string.Equals(m?.Trim(), PaymentMode.Credit, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(m?.Trim(), PaymentMode.SavingsRedemption, StringComparison.OrdinalIgnoreCase))
                .WithMessage("Settlement payment mode must be a received tender mode (not Credit or SavingsRedemption); leave unsettled difference as customer credit.");
        });
    }
}
