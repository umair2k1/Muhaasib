using FluentValidation;
using Muhaasib.Domain.Customers;

namespace Muhaasib.Application.Customers.Crud.GetCustomers;

public class GetCustomersValidator : AbstractValidator<GetCustomersQuery>
{
    public const int MaxSearchLength = 200;

    public GetCustomersValidator()
    {
        RuleFor(x => x.Search)
            .Cascade(CascadeMode.Stop)
            .Must(s => !Customer.ContainsInvalidCharacters(s!))
            .WithErrorCode("invalid_customer_search")
            .WithMessage("Search term contains invalid characters.")
            .Must(s => s!.Trim().Length <= MaxSearchLength)
            .WithErrorCode("invalid_customer_search")
            .WithMessage($"Search term must be {MaxSearchLength} characters or fewer.")
            .When(x => x.Search is not null);

        RuleFor(x => x.Label)
            .Cascade(CascadeMode.Stop)
            .Must(l => !Customer.ContainsInvalidCharacters(l!))
            .WithErrorCode("invalid_customer_label")
            .WithMessage("Label filter contains invalid characters.")
            .Must(l => l!.Trim().Length <= Customer.MaxLabelLength)
            .WithErrorCode("invalid_customer_label")
            .WithMessage($"Label filter must be {Customer.MaxLabelLength} characters or fewer.")
            .When(x => x.Label is not null);
    }
}
