using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Security;

namespace Muhaasib.Application.Security;

internal static class KeyLifecycleHelper
{
    public const int MinRecoveryPassphraseLength = 12;
    public const int MaxRecoveryPassphraseLength = 256;

    public static TenantEncryptionKeyDto ToDto(TenantEncryptionKey key) => new(
        key.Id,
        key.KeyVersion,
        key.Algorithm,
        key.Status,
        key.MasterKeyId,
        key.KeyFingerprint,
        key.HasRecoveryWrapping,
        key.CreatedByUserId,
        key.CreatedByDeviceId,
        key.CreatedAt,
        key.RotatedAt,
        key.RevokedAt,
        key.RevocationReason,
        key.RowVersion);

    public static async Task<TenantEncryptionKey> CreateNextActiveKeyAsync(
        IAppDbContext db,
        IHybridEncryptionService crypto,
        IAccessScope scope,
        IClientRequestContext clientContext,
        IBusinessClock clock,
        IAuditWriter audit,
        int nextVersion,
        string? recoveryPassphrase,
        string auditAction,
        string? reason,
        CancellationToken ct)
    {
        var keyBytes = crypto.GenerateKeyBytes();
        try
        {
            var wrapped = crypto.WrapWithServerMasterKey(scope.TenantId, nextVersion, keyBytes);
            RecoveryWrappingBundle? recovery = null;
            if (!string.IsNullOrWhiteSpace(recoveryPassphrase))
            {
                recovery = crypto.WrapWithRecoveryPassphrase(scope.TenantId, nextVersion, keyBytes, recoveryPassphrase);
            }

            var deviceId = RequestAttribution.ResolveDeviceId(scope, clientContext);
            var key = TenantEncryptionKey.CreateActive(
                scope.TenantId,
                nextVersion,
                wrapped.MasterKeyId,
                wrapped.KeyFingerprint,
                wrapped.WrappedKey,
                scope.UserId,
                deviceId,
                clock.UtcNow,
                recovery?.WrappedKey,
                recovery?.SaltBase64,
                recovery?.KdfParamsJson);

            await db.Set<TenantEncryptionKey>().AddAsync(key, ct);
            await audit.WriteAsync(
                branchId: null,
                action: auditAction,
                entityType: nameof(TenantEncryptionKey),
                entityId: key.Id.ToString(),
                changes: new
                {
                    key.KeyVersion,
                    key.Algorithm,
                    key.MasterKeyId,
                    key.KeyFingerprint,
                    HasRecoveryKey = key.HasRecoveryWrapping,
                    Reason = reason
                },
                ct: ct);

            return key;
        }
        finally
        {
            Array.Clear(keyBytes);
        }
    }

    public static async Task<int> GetNextKeyVersionAsync(IAppDbContext db, Guid tenantId, CancellationToken ct)
    {
        var maxVersion = await db.Set<TenantEncryptionKey>()
            .Where(k => k.TenantId == tenantId)
            .Select(k => (int?)k.KeyVersion)
            .MaxAsync(ct) ?? 0;

        if (maxVersion >= TenantEncryptionKey.MaxKeyVersion)
        {
            throw new DomainValidationException(
                "encryption_key_version_exhausted",
                $"Maximum encryption key version ({TenantEncryptionKey.MaxKeyVersion}) has been reached for this tenant.");
        }

        return checked(maxVersion + 1);
    }
}
