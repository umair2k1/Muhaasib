using FluentValidation;

namespace Muhaasib.Application.Settings.SetCreditLimitPolicy;

public class SetCreditLimitPolicyValidator : AbstractValidator<SetCreditLimitPolicyCommand>
{
    public SetCreditLimitPolicyValidator()
    {
        RuleFor(x => x.DefaultBreachMode).NotEmpty().MaximumLength(64);
    }
}
