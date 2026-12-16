using FluentValidation;

namespace Muhaasib.Application.Security.VerifyRecoveryPassphrase;

public class VerifyRecoveryPassphraseValidator : AbstractValidator<VerifyRecoveryPassphraseQuery>
{
    public VerifyRecoveryPassphraseValidator()
    {
        RuleFor(x => x.RecoveryPassphrase)
            .NotEmpty().WithMessage("Recovery passphrase is required.")
            .MaximumLength(KeyLifecycleHelper.MaxRecoveryPassphraseLength);

        When(x => x.KeyVersion.HasValue, () =>
        {
            RuleFor(x => x.KeyVersion!.Value).GreaterThanOrEqualTo(1);
        });
    }
}
