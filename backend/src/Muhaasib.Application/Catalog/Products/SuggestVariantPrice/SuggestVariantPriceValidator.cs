using FluentValidation;

namespace Muhaasib.Application.Catalog.Products.SuggestVariantPrice;

public class SuggestVariantPriceValidator : AbstractValidator<SuggestVariantPriceCommand>
{
    public SuggestVariantPriceValidator()
    {
        RuleFor(x => x.ProductId).NotEmpty();
        RuleFor(x => x.VariantId).NotEmpty();
        RuleFor(x => x.SellPrice).GreaterThanOrEqualTo(0m).When(x => x.SellPrice.HasValue);
        RuleFor(x => x.WholesalePrice).GreaterThanOrEqualTo(0m).When(x => x.WholesalePrice.HasValue);
        RuleFor(x => x.MinimumSellingPrice).GreaterThanOrEqualTo(0m).When(x => x.MinimumSellingPrice.HasValue);
        RuleFor(x => x)
            .Must(x => x.SellPrice.HasValue || x.WholesalePrice.HasValue || x.MinimumSellingPrice.HasValue)
            .WithMessage("At least one suggested price (sellPrice, wholesalePrice, or minimumSellingPrice) is required.");
    }
}
