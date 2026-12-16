using FluentValidation;
using Muhaasib.Domain.Security;

namespace Muhaasib.Application.Security.RotateTenantKey;

public class RotateTenantKeyValidator : AbstractValidator<RotateTenantKeyCommand>
{
    public RotateTenantKeyValidator()
    {
        When(x => x.RecoveryPassphrase is not null, () =>
        {
            RuleFor(x => x.RecoveryPassphrase)
                .NotEmpty().WithMessage("Recovery passphrase cannot be blank when supplied.")
                .MinimumLength(KeyLifecycleHelper.MinRecoveryPassphraseLength)
                .MaximumLength(KeyLifecycleHelper.MaxRecoveryPassphraseLength);
        });

        RuleFor(x => x.Reason)
            .MaximumLength(TenantEncryptionKey.MaxReasonLength)
            .Must(r => r is null || !r.Contains('\0')).WithMessage("Reason cannot contain NUL characters.");
    }
}
