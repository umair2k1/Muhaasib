using FluentValidation;

namespace Muhaasib.Application.Customers.Crud.UpdateCustomerProfile;

public class UpdateCustomerProfileValidator : AbstractValidator<UpdateCustomerProfileCommand>
{
    public UpdateCustomerProfileValidator()
    {
        RuleFor(x => x.Address)
            .ValidCustomerAddress()
            .When(x => x.Address is not null);

        this.ApplyCustomerLabelsRules(x => x.Labels);
    }
}
