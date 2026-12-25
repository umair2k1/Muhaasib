using FluentValidation;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Application.Suppliers.CreateReturn;

public class CreateSupplierReturnValidator : AbstractValidator<CreateSupplierReturnCommand>
{
    public CreateSupplierReturnValidator()
    {
        RuleFor(x => x.SupplierId)
            .NotEmpty().WithMessage("SupplierId is required.");

        RuleFor(x => x.ReturnDate)
            .NotEmpty().WithMessage("ReturnDate is required.");

        RuleFor(x => x.SettlementType)
            .NotEmpty().WithMessage("SettlementType is required.")
            .Must(SettlementType.IsValid).WithMessage("Invalid settlement type.");

        RuleFor(x => x.Lines)
            .NotEmpty().WithMessage("At least one return line is required.");

        RuleFor(x => x.Reason)
            .MaximumLength(500)
            .Must(NoNul).WithMessage("Reason must not contain NUL characters.");

        RuleFor(x => x.Notes)
            .MaximumLength(1000)
            .Must(NoNul).WithMessage("Notes must not contain NUL characters.");

        RuleFor(x => x.SupplierGstin)
            .MaximumLength(20)
            .Must(NoNul).WithMessage("SupplierGstin must not contain NUL characters.");

        RuleFor(x => x.PlaceOfSupplyStateCode)
            .Matches(@"^(0[1-9]|[12][0-9]|3[0-8]|97|99)$")
            .When(x => !string.IsNullOrWhiteSpace(x.PlaceOfSupplyStateCode))
            .WithMessage("PlaceOfSupplyStateCode must be a valid 2-digit Indian GST state code (01-38, 97, or 99).");

        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ItemName)
                .NotEmpty().WithMessage("Item name is required.")
                .MaximumLength(200)
                .Must(NoNul).WithMessage("Item name must not contain NUL characters.");

            line.RuleFor(l => l.HsnCode)
                .MaximumLength(32)
                .Must(NoNul).WithMessage("HSN code must not contain NUL characters.");

            line.RuleFor(l => l.Qty)
                .GreaterThan(0).WithMessage("Quantity must be greater than zero.");

            line.RuleFor(l => l.ReturnRate)
                .GreaterThanOrEqualTo(0).WithMessage("Return rate cannot be negative.");

            line.RuleFor(l => l.PurchasePrice)
                .GreaterThanOrEqualTo(0).WithMessage("Purchase price cannot be negative.");

            line.RuleFor(l => l.GstRate)
                .InclusiveBetween(0m, 100m)
                .Must(r => !r.HasValue || decimal.Round(r.Value, 2) == r.Value)
                .When(l => l.GstRate.HasValue)
                .WithMessage("GST rate must be between 0 and 100 with at most 2 decimal places.");
        });
    }

    private static bool NoNul(string? value) => value is null || !value.Contains('\0');
}
