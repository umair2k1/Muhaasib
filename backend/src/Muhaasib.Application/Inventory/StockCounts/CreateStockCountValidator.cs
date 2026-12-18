using FluentValidation;

namespace Muhaasib.Application.Inventory.StockCounts;

public class CreateStockCountValidator : AbstractValidator<CreateStockCountCommand>
{
    public CreateStockCountValidator()
    {
        RuleFor(x => x.Notes)
            .MaximumLength(500).WithMessage("Notes cannot exceed 500 characters.")
            .Must(n => n is null || !n.Contains('\0')).WithMessage("Notes cannot contain NUL characters.");

        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ProductId)
                .NotEmpty().WithMessage("Product ID is required.");
            line.RuleFor(l => l.CountedQty)
                .GreaterThanOrEqualTo(0).WithMessage("Counted quantity cannot be negative.");
            line.RuleFor(l => l.Notes)
                .MaximumLength(300).WithMessage("Line notes cannot exceed 300 characters.")
                .Must(n => n is null || !n.Contains('\0')).WithMessage("Line notes cannot contain NUL characters.");
        });
    }
}
