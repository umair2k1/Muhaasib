using FluentValidation;

namespace Muhaasib.Application.Sales.Warranties.ActivateWarranty;

public class ActivateWarrantyValidator : AbstractValidator<ActivateWarrantyCommand>
{
    public ActivateWarrantyValidator()
    {
        RuleFor(x => x.RegistrationId).NotEmpty();
        RuleFor(x => x.WarrantyMonthsOverride)
            .GreaterThan(0)
            .When(x => x.WarrantyMonthsOverride.HasValue)
            .WithMessage("Warranty months override must be positive.");
    }
}
