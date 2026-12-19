using FluentValidation;

namespace Muhaasib.Application.Customers.Crud.CreateCustomer;

public class CreateCustomerValidator : AbstractValidator<CreateCustomerCommand>
{
    public CreateCustomerValidator()
    {
        RuleFor(x => x.Address)
            .ValidCustomerAddress()
            .When(x => x.Address is not null);

        this.ApplyCustomerLabelsRules(x => x.Labels);
    }
}
