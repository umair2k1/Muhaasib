using FluentValidation;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales.Checkout;

public class CheckoutValidator : AbstractValidator<CheckoutCommand>
{
    public CheckoutValidator()
    {
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Cart cannot be empty.");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.Qty)
                .GreaterThan(0m)
                .Must(QuantityRules.HasValidScale)
                .WithMessage($"Quantity cannot have more than {QuantityRules.MaxScale} decimal places.");
            line.RuleFor(l => l.Unit)
                .Must(u => string.IsNullOrWhiteSpace(u) || UnitOfMeasure.IsValid(u))
                .WithMessage($"Unit must be one of: {string.Join(", ", UnitOfMeasure.All)}.");
            line.RuleFor(l => l.OverridePricePerUnit).GreaterThanOrEqualTo(0)
                .When(l => l.OverridePricePerUnit.HasValue);
            line.RuleFor(l => l.PriceTier)
                .Must(t => string.IsNullOrWhiteSpace(t) || PriceTier.All.Any(p => p.Equals(t.Trim(), StringComparison.OrdinalIgnoreCase)))
                .WithMessage("PriceTier must be Retail, Wholesale, or Exchange.");
            line.RuleFor(l => l.DiscountAmount)
                .GreaterThanOrEqualTo(0)
                .When(l => l.DiscountAmount.HasValue);
            line.RuleFor(l => l.DiscountPercent)
                .InclusiveBetween(0m, 100m)
                .Must(p => !p.HasValue || decimal.Round(p.Value, 2) == p.Value)
                .WithMessage("DiscountPercent cannot have more than 2 decimal places.")
                .When(l => l.DiscountPercent.HasValue);
            line.RuleFor(l => l)
                .Must(l => !(l.DiscountAmount is > 0m && l.DiscountPercent is > 0m))
                .WithMessage("Specify either DiscountAmount or DiscountPercent per line, not both.");
        });
        RuleFor(x => x.InvoiceDiscount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.InvoiceDiscountPercent)
            .InclusiveBetween(0m, 100m)
            .WithErrorCode("invalid_invoice_discount")
            .WithMessage("InvoiceDiscountPercent must be between 0 and 100.")
            .Must(p => !p.HasValue || decimal.Round(p.Value, 2) == p.Value)
            .WithErrorCode("invalid_invoice_discount")
            .WithMessage("InvoiceDiscountPercent cannot have more than 2 decimal places.")
            .When(x => x.InvoiceDiscountPercent.HasValue);
        RuleFor(x => x)
            .Must(x => !(x.InvoiceDiscount > 0m && x.InvoiceDiscountPercent is > 0m))
            .WithErrorCode("invalid_invoice_discount")
            .WithMessage("Specify either InvoiceDiscount or InvoiceDiscountPercent, not both.");
        RuleFor(x => x.InvoiceType).Must(t => string.IsNullOrWhiteSpace(t) || InvoiceType.All.Contains(InvoiceType.Normalize(t)))
            .WithMessage("Invoice type must be TaxInvoice, BillOfSupply, CashMemo, Estimate, or Quotation.");
        RuleFor(x => x.PlaceOfSupplyStateCode)
            .Matches(@"^(0[1-9]|[12][0-9]|3[0-8]|97|99)$")
            .When(x => !string.IsNullOrWhiteSpace(x.PlaceOfSupplyStateCode))
            .WithMessage("PlaceOfSupplyStateCode must be a valid 2-digit Indian GST state code (01-38, 97, or 99).");
        RuleFor(x => x.Payments).NotNull();
        RuleForEach(x => x.Payments).ChildRules(p =>
        {
            p.RuleFor(x => x.Amount).GreaterThan(0);
            p.RuleFor(x => x.PaymentMode)
                .Must(m => !string.IsNullOrWhiteSpace(m) && PaymentMode.CheckoutTenderModes.Contains(m.Trim()))
                .WithErrorCode("invalid_payment_mode")
                .WithMessage("PaymentMode must be a valid tender mode (Cash, UPI, DebitCard, CreditCard, Card, or SavingsRedemption). Credit cannot be recorded as paid tender.");
        });
        RuleFor(x => x)
            .Must(x => x.CustomerId is not null || !string.IsNullOrWhiteSpace(x.WalkInCustomerName) || true)
            .WithMessage("A walk-in name is recommended when no customer is selected.");
    }
}
