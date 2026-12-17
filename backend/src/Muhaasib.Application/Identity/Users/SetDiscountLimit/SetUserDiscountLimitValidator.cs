using FluentValidation;

namespace Muhaasib.Application.Identity.Users.SetDiscountLimit;

public class SetUserDiscountLimitValidator : AbstractValidator<SetUserDiscountLimitCommand>
{
    public SetUserDiscountLimitValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        RuleFor(x => x.MaxDiscountPercent)
            .InclusiveBetween(0m, 100m)
            .When(x => x.MaxDiscountPercent.HasValue)
            .WithMessage("Max discount percent must be between 0 and 100.");
        RuleFor(x => x.MaxDiscountAmount)
            .GreaterThanOrEqualTo(0m)
            .When(x => x.MaxDiscountAmount.HasValue)
            .WithMessage("Max discount amount cannot be negative.");
    }
}
