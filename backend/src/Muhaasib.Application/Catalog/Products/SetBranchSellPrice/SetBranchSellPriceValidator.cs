using FluentValidation;

namespace Muhaasib.Application.Catalog.Products.SetBranchSellPrice;

public class SetBranchSellPriceValidator : AbstractValidator<SetBranchSellPriceCommand>
{
    public SetBranchSellPriceValidator()
    {
        RuleFor(x => x.ProductId)
            .NotEmpty().WithMessage("Product ID is required.");

        RuleFor(x => x.BranchId)
            .NotEmpty().WithMessage("Branch ID is required.");

        When(x => x.SellPriceOverride.HasValue, () =>
        {
            RuleFor(x => x.SellPriceOverride!.Value)
                .GreaterThanOrEqualTo(0)
                .WithMessage("Sell price override cannot be negative.");
        });
    }
}
