using FluentValidation;

namespace Muhaasib.Application.Tenancy.LocationTypes.UpdateLocationType;

public class UpdateLocationTypeValidator : AbstractValidator<UpdateLocationTypeCommand>
{
    public UpdateLocationTypeValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x)
            .Must(x => x.HoldsInventory || x.MaintainsCashBalance)
            .WithMessage("A location type must either hold inventory or maintain a cash balance.");
    }
}
