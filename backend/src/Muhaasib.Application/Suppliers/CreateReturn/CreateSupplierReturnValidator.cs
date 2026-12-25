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

        RuleFor(x => x.PlaceOfSupplyStateCode)
            .Matches(@"^(0[1-9]|[12][0-9]|3[0-8]|97|99)$")
            .When(x => !string.IsNullOrWhiteSpace(x.PlaceOfSupplyStateCode))
            .WithMessage("PlaceOfSupplyStateCode must be a valid 2-digit Indian GST state code (01-38, 97, or 99).");

        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ItemName)
                .NotEmpty().WithMessage("Item name is required.");

            line.RuleFor(l => l.Qty)
                .GreaterThan(0).WithMessage("Quantity must be greater than zero.");

            line.RuleFor(l => l.ReturnRate)
                .GreaterThanOrEqualTo(0).WithMessage("Return rate cannot be negative.");

            line.RuleFor(l => l.PurchasePrice)
                .GreaterThanOrEqualTo(0).WithMessage("Purchase price cannot be negative.");

            line.RuleFor(l => l.GstRate)
                .GreaterThanOrEqualTo(0)
                .When(l => l.GstRate.HasValue)
                .WithMessage("GST rate cannot be negative.");
        });
    }
}
