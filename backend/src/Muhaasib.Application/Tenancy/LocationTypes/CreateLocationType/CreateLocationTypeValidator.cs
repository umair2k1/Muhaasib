using FluentValidation;

namespace Muhaasib.Application.Tenancy.LocationTypes.CreateLocationType;

public class CreateLocationTypeValidator : AbstractValidator<CreateLocationTypeCommand>
{
    public CreateLocationTypeValidator()
    {
        RuleFor(x => x.Code)
            .NotEmpty()
            .Matches("^[A-Za-z][A-Za-z0-9_-]{1,49}$")
            .WithMessage("Code must be 2-50 characters (letters, digits, hyphens, underscores), starting with a letter.");

        RuleFor(x => x.Name)
            .NotEmpty()
            .MaximumLength(100);

        RuleFor(x => x)
            .Must(x => x.HoldsInventory || x.MaintainsCashBalance)
            .WithMessage("A location type must either hold inventory or maintain a cash balance.");
    }
}
