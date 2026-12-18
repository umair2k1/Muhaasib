using FluentValidation;

namespace Muhaasib.Application.Inventory.Damaged;

public class RecordDamagedStockValidator : AbstractValidator<RecordDamagedStockCommand>
{
    public RecordDamagedStockValidator()
    {
        RuleFor(x => x.ProductId)
            .NotEmpty().WithMessage("Product ID is required.");

        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage("Reason is required.")
            .MaximumLength(500).WithMessage("Reason cannot exceed 500 characters.")
            .Must(r => r is null || !r.Contains('\0')).WithMessage("Reason cannot contain NUL characters.");

        RuleForEach(x => x.SerialNumbers)
            .Must(s => s is null || !s.Contains('\0')).WithMessage("Serial/IMEI cannot contain NUL characters.");

        RuleFor(x => x.Action)
            .NotEmpty()
            .Must(a => DamagedStockAction.All.Contains(a, StringComparer.Ordinal))
            .WithMessage($"Action must be one of: {string.Join(", ", DamagedStockAction.All)}.");

        RuleFor(x => x.QtyDelta)
            .NotEqual(0).WithMessage("Quantity delta cannot be zero.");

        When(x => x.Action == DamagedStockAction.MoveFromSellable, () =>
        {
            RuleFor(x => x.QtyDelta)
                .GreaterThan(0).WithMessage("Quantity moved from sellable to damaged must be positive.");
        });
    }
}
