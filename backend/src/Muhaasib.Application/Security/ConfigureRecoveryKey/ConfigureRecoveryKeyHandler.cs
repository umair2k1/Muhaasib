using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Security;

namespace Muhaasib.Application.Security.ConfigureRecoveryKey;

public class ConfigureRecoveryKeyHandler : IRequestHandler<ConfigureRecoveryKeyCommand, TenantEncryptionKeyDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IClientRequestContext _clientContext;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IHybridEncryptionService _crypto;

    public ConfigureRecoveryKeyHandler(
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

    public async Task<TenantEncryptionKeyDto> Handle(ConfigureRecoveryKeyCommand request, CancellationToken ct)
    {
        var activeKey = await _db.Set<TenantEncryptionKey>()
            .FirstOrDefaultAsync(k => k.TenantId == _scope.TenantId && k.Status == EncryptionKeyStatus.Active, ct);

        if (activeKey is null)
        {
            var maxVersion = await KeyLifecycleHelper.GetMaxKeyVersionAsync(_db, _scope.TenantId, ct);
            var initialized = await KeyLifecycleHelper.CreateNextActiveKeyAsync(
                _db,
                _crypto,
                _scope,
                _clientContext,
                _clock,
                _audit,
                maxVersion + 1,
                request.RecoveryPassphrase,
                "encryption_key.initialized",
                "Initialized alongside owner recovery key setup",
                ct);

            await _db.SaveChangesAsync(ct);
            return KeyLifecycleHelper.ToDto(initialized);
        }

        var keyBytes = _crypto.UnwrapWithServerMasterKey(
            _scope.TenantId,
            activeKey.KeyVersion,
            activeKey.MasterKeyId,
            activeKey.ServerWrappedKey);

        try
        {
            var bundle = _crypto.WrapWithRecoveryPassphrase(
                _scope.TenantId,
                activeKey.KeyVersion,
                keyBytes,
                request.RecoveryPassphrase);

            activeKey.SetRecoveryWrapping(bundle.WrappedKey, bundle.SaltBase64, bundle.KdfParamsJson);
        }
        finally
        {
            Array.Clear(keyBytes);
        }

        await _audit.WriteAsync(
            branchId: null,
            action: "encryption_key.recovery_configured",
            entityType: nameof(TenantEncryptionKey),
            entityId: activeKey.Id.ToString(),
            changes: new
            {
                activeKey.KeyVersion,
                activeKey.KeyFingerprint,
                HasRecoveryKey = true
            },
            ct: ct);

        await _db.SaveChangesAsync(ct);
        return KeyLifecycleHelper.ToDto(activeKey);
    }
}
