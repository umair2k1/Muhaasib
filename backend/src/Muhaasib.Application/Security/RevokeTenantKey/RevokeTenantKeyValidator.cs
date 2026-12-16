using FluentValidation;
using Muhaasib.Domain.Security;

namespace Muhaasib.Application.Security.RevokeTenantKey;

public class RevokeTenantKeyValidator : AbstractValidator<RevokeTenantKeyCommand>
{
    public RevokeTenantKeyValidator()
    {
        RuleFor(x => x.KeyVersion)
            .GreaterThanOrEqualTo(1);

        RuleFor(x => x.Reason)
            .MaximumLength(TenantEncryptionKey.MaxReasonLength)
            .Must(r => r is null || !r.Contains('\0')).WithMessage("Reason cannot contain NUL characters.");

        When(x => x.ReplacementRecoveryPassphrase is not null, () =>
        {
            RuleFor(x => x.ReplacementRecoveryPassphrase)
                .NotEmpty().WithMessage("Replacement recovery passphrase cannot be blank when supplied.")
                .MinimumLength(KeyLifecycleHelper.MinRecoveryPassphraseLength)
                .MaximumLength(KeyLifecycleHelper.MaxRecoveryPassphraseLength);
        });
    }
}
