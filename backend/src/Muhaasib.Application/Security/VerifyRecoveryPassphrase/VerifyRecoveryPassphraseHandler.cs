using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Security;

namespace Muhaasib.Application.Security.VerifyRecoveryPassphrase;

public class VerifyRecoveryPassphraseHandler : IRequestHandler<VerifyRecoveryPassphraseQuery, RecoveryVerificationResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IHybridEncryptionService _crypto;

    public VerifyRecoveryPassphraseHandler(
        IAppDbContext db,
        IAccessScope scope,
        IHybridEncryptionService crypto)
    {
        _db = db;
        _scope = scope;
        _crypto = crypto;
    }

    public async Task<RecoveryVerificationResult> Handle(VerifyRecoveryPassphraseQuery request, CancellationToken ct)
    {
        var query = _db.Set<TenantEncryptionKey>()
            .AsNoTracking()
            .Where(k => k.TenantId == _scope.TenantId);

        var key = request.KeyVersion.HasValue
            ? await query.FirstOrDefaultAsync(k => k.KeyVersion == request.KeyVersion.Value, ct)
            : await query.FirstOrDefaultAsync(k => k.Status == EncryptionKeyStatus.Active, ct);

        if (key is null)
            throw new DomainException("encryption_key_not_found", "No matching encryption key version was found.");

        if (!key.HasRecoveryWrapping)
            throw new DomainException("recovery_key_not_configured", $"Key version {key.KeyVersion} does not have an owner recovery passphrase configured.");

        var unwrapped = _crypto.UnwrapWithRecoveryPassphrase(
            _scope.TenantId,
            key.KeyVersion,
            key.RecoveryWrappedKey!,
            key.RecoveryKdfSalt!,
            key.RecoveryKdfParams!,
            request.RecoveryPassphrase);

        try
        {
            var fingerprint = _crypto.ComputeKeyFingerprint(unwrapped);
            var verified = string.Equals(fingerprint, key.KeyFingerprint, StringComparison.Ordinal);
            return new RecoveryVerificationResult(verified, key.KeyVersion, key.KeyFingerprint);
        }
        finally
        {
            Array.Clear(unwrapped);
        }
    }
}
