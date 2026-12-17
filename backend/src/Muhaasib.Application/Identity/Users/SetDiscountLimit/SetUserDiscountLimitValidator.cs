using FluentValidation;

namespace Muhaasib.Application.Identity.Users.SetDiscountLimit;

public class SetUserDiscountLimitValidator : AbstractValidator<SetUserDiscountLimitCommand>
{
    private const decimal MaxNumeric18Scale2 = 9_999_999_999_999_999.99m;

    public SetUserDiscountLimitValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        RuleFor(x => x.MaxDiscountPercent)
            .InclusiveBetween(0m, 100m)
            .Must(HaveAtMostTwoDecimals)
            .When(x => x.MaxDiscountPercent.HasValue)
            .WithMessage("Max discount percent must be between 0 and 100 with at most 2 decimal places.");
        RuleFor(x => x.MaxDiscountAmount)
            .InclusiveBetween(0m, MaxNumeric18Scale2)
            .Must(HaveAtMostTwoDecimals)
            .When(x => x.MaxDiscountAmount.HasValue)
            .WithMessage("Max discount amount must be between 0 and 9999999999999999.99 with at most 2 decimal places.");
    }

    private static bool HaveAtMostTwoDecimals(decimal? value) =>
        !value.HasValue || decimal.Round(value.Value, 2) == value.Value;
}
