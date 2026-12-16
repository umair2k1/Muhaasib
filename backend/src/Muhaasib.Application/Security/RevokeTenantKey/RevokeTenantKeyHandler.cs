using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Security;

namespace Muhaasib.Application.Security.RevokeTenantKey;

public class RevokeTenantKeyHandler : IRequestHandler<RevokeTenantKeyCommand, RevokeTenantKeyResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IClientRequestContext _clientContext;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IHybridEncryptionService _crypto;

    public RevokeTenantKeyHandler(
        IAppDbContext db,
        IAccessScope scope,
        IClientRequestContext clientContext,
        IBusinessClock clock,
        IAuditWriter audit,
        IHybridEncryptionService crypto)
    {
        _db = db;
        _scope = scope;
        _clientContext = clientContext;
        _clock = clock;
        _audit = audit;
        _crypto = crypto;
    }

    public async Task<RevokeTenantKeyResult> Handle(RevokeTenantKeyCommand request, CancellationToken ct)
    {
        var target = await _db.Set<TenantEncryptionKey>()
            .FirstOrDefaultAsync(k => k.TenantId == _scope.TenantId && k.KeyVersion == request.KeyVersion, ct);

        if (target is null)
            throw new DomainException("encryption_key_not_found", $"Encryption key version {request.KeyVersion} was not found.");

        var wasActive = target.Status == EncryptionKeyStatus.Active;
        int? replacementVersion = wasActive
            ? await KeyLifecycleHelper.GetNextKeyVersionAsync(_db, _scope.TenantId, ct)
            : null;
        target.Revoke(_scope.UserId, _clock.UtcNow, request.Reason);

        await _audit.WriteAsync(
            branchId: null,
            action: "encryption_key.revoked",
            entityType: nameof(TenantEncryptionKey),
            entityId: target.Id.ToString(),
            changes: new
            {
                target.KeyVersion,
                target.KeyFingerprint,
                WasActive = wasActive,
                Reason = target.RevocationReason
            },
            ct: ct);

        TenantEncryptionKey? replacement = null;
        if (replacementVersion.HasValue)
        {
            replacement = await KeyLifecycleHelper.CreateNextActiveKeyAsync(
                _db,
                _crypto,
                _scope,
                _clientContext,
                _clock,
                _audit,
                replacementVersion.Value,
                request.ReplacementRecoveryPassphrase,
                "encryption_key.rotated",
                $"Replacement issued after revoking key version {target.KeyVersion}",
                ct);
        }

        await _db.SaveChangesAsync(ct);

        return new RevokeTenantKeyResult(
            KeyLifecycleHelper.ToDto(target),
            replacement is null ? null : KeyLifecycleHelper.ToDto(replacement));
    }
}
