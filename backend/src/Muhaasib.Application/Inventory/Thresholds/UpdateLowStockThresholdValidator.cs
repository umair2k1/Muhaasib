using FluentValidation;

namespace Muhaasib.Application.Inventory.Thresholds;

public class UpdateLowStockThresholdValidator : AbstractValidator<UpdateLowStockThresholdCommand>
{
    public UpdateLowStockThresholdValidator()
    {
        RuleFor(x => x.ProductId)
            .NotEmpty().WithMessage("Product ID is required.");

        RuleFor(x => x.LowStockThreshold)
            .GreaterThanOrEqualTo(0).WithMessage("Low-stock threshold cannot be negative.");
    }
}
