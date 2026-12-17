using FluentValidation;
using Muhaasib.Domain.Catalog;

namespace Muhaasib.Application.Catalog.Categories.CreateCategory;

public class CreateCategoryValidator : AbstractValidator<CreateCategoryCommand>
{
    public CreateCategoryValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Description).MaximumLength(500).When(x => x.Description != null);
        RuleForEach(x => x.Attributes).ChildRules(attr =>
        {
            attr.RuleFor(a => a.Name).NotEmpty().MaximumLength(100);
            attr.RuleFor(a => a.Key).MaximumLength(64).When(a => a.Key != null);
            attr.RuleFor(a => a.DataType)
                .Must(AttributeDataTypes.IsValid)
                .WithMessage($"DataType must be one of: {string.Join(", ", AttributeDataTypes.All)}.");
            attr.RuleFor(a => a.Unit).MaximumLength(30).When(a => a.Unit != null);
        });
    }
}
