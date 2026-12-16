using FluentValidation;

namespace Muhaasib.Application.Security.ConfigureRecoveryKey;

public class ConfigureRecoveryKeyValidator : AbstractValidator<ConfigureRecoveryKeyCommand>
{
    public ConfigureRecoveryKeyValidator()
    {
        RuleFor(x => x.RecoveryPassphrase)
            .NotEmpty().WithMessage("Recovery passphrase is required.")
            .MinimumLength(KeyLifecycleHelper.MinRecoveryPassphraseLength)
            .MaximumLength(KeyLifecycleHelper.MaxRecoveryPassphraseLength);
    }
}
