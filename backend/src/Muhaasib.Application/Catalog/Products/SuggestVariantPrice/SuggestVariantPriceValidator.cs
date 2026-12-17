using FluentValidation;

namespace Muhaasib.Application.Catalog.Products.SuggestVariantPrice;

public class SuggestVariantPriceValidator : AbstractValidator<SuggestVariantPriceCommand>
{
    private const decimal MaxNumeric18Scale2 = 9_999_999_999_999_999.99m;

    public SuggestVariantPriceValidator()
    {
        RuleFor(x => x.ProductId).NotEmpty();
        RuleFor(x => x.VariantId).NotEmpty();

        RuleFor(x => x.SellPrice)
            .InclusiveBetween(0m, MaxNumeric18Scale2)
            .Must(HaveAtMostTwoDecimals)
            .When(x => x.SellPrice.HasValue)
            .WithMessage("SellPrice must be between 0 and 9999999999999999.99 with at most 2 decimal places.");

        RuleFor(x => x.WholesalePrice)
            .InclusiveBetween(0m, MaxNumeric18Scale2)
            .Must(HaveAtMostTwoDecimals)
            .When(x => x.WholesalePrice.HasValue)
            .WithMessage("WholesalePrice must be between 0 and 9999999999999999.99 with at most 2 decimal places.");

        RuleFor(x => x.MinimumSellingPrice)
            .InclusiveBetween(0m, MaxNumeric18Scale2)
            .Must(HaveAtMostTwoDecimals)
            .When(x => x.MinimumSellingPrice.HasValue)
            .WithMessage("MinimumSellingPrice must be between 0 and 9999999999999999.99 with at most 2 decimal places.");

        RuleFor(x => x.Reason)
            .MaximumLength(500)
            .Must(r => !r.Contains('\0'))
            .WithMessage("Reason cannot contain NUL characters.")
            .When(x => x.Reason != null);

        RuleFor(x => x)
            .Must(x => x.SellPrice.HasValue || x.WholesalePrice.HasValue || x.MinimumSellingPrice.HasValue)
            .WithMessage("At least one suggested price (sellPrice, wholesalePrice, or minimumSellingPrice) is required.");
    }

    private static bool HaveAtMostTwoDecimals(decimal? value) =>
        !value.HasValue || decimal.Round(value.Value, 2) == value.Value;
}
