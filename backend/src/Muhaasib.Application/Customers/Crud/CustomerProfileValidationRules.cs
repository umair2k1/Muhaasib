using System.Linq.Expressions;
using FluentValidation;
using Muhaasib.Domain.Customers;

namespace Muhaasib.Application.Customers.Crud;

internal static class CustomerProfileValidationRules
{
    public static IRuleBuilderOptions<T, string?> ValidCustomerAddress<T>(
        this IRuleBuilderInitial<T, string?> ruleBuilder) =>
        ruleBuilder
            .Cascade(CascadeMode.Stop)
            .Must(a => !Customer.ContainsInvalidCharacters(a!))
            .WithErrorCode("invalid_customer_address")
            .WithMessage("Customer address contains invalid characters.")
            .Must(a => a!.Trim().Length <= Customer.MaxAddressLength)
            .WithErrorCode("invalid_customer_address")
            .WithMessage($"Customer address must be {Customer.MaxAddressLength} characters or fewer.");

    public static void ApplyCustomerLabelsRules<T>(
        this AbstractValidator<T> validator,
        Expression<Func<T, IReadOnlyList<string>?>> labelsSelector)
    {
        var getLabels = labelsSelector.Compile();
        var asEnumerable = Expression.Lambda<Func<T, IEnumerable<string>>>(
            Expression.Convert(labelsSelector.Body, typeof(IEnumerable<string>)),
            labelsSelector.Parameters);

        validator.RuleFor(labelsSelector)
            .Cascade(CascadeMode.Stop)
            .Must(l => l!.Count <= Customer.MaxLabelsCount * 5)
            .WithErrorCode("invalid_customer_labels")
            .WithMessage($"Labels list exceeds the maximum allowed payload size ({Customer.MaxLabelsCount * 5} entries).")
            .Must(l => l!.Where(x => x is not null).Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count() <= Customer.MaxLabelsCount)
            .WithErrorCode("invalid_customer_labels")
            .WithMessage($"A customer can have at most {Customer.MaxLabelsCount} labels.")
            .When(x => getLabels(x) is not null);

        validator.RuleForEach(asEnumerable)
            .Cascade(CascadeMode.Stop)
            .Must(l => l is not null)
            .WithErrorCode("invalid_customer_label")
            .WithMessage("Customer labels cannot contain null entries.")
            .Must(l => !Customer.ContainsInvalidCharacters(l))
            .WithErrorCode("invalid_customer_label")
            .WithMessage("Customer label contains invalid characters.")
            .Must(l => l.Trim().Length > 0)
            .WithErrorCode("invalid_customer_label")
            .WithMessage("Customer labels cannot be blank.")
            .Must(l => l.Trim().Length <= Customer.MaxLabelLength)
            .WithErrorCode("invalid_customer_label")
            .WithMessage($"Each customer label must be {Customer.MaxLabelLength} characters or fewer.")
            .When(x => getLabels(x) is not null);
    }
}
