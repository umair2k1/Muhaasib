using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Security;

/// <summary>
/// Versioned tenant encryption key metadata and wrapped key material (§18.3).
/// Never stores or exposes plaintext key bytes; tracks server master-key wrapping and optional owner recovery wrapping.
/// </summary>
public class TenantEncryptionKey
{
    public const int MaxAlgorithmLength = 32;
    public const int MaxFingerprintLength = 64;
    public const int MaxMasterKeyIdLength = 64;
    public const int MaxWrappedKeyLength = 1024;
    public const int MaxSaltLength = 128;
    public const int MaxKdfParamsLength = 256;
    public const int MaxDeviceIdLength = 128;
    public const int MaxReasonLength = 500;
    public const int MaxKeyVersion = int.MaxValue - 1;
    public const string DefaultAlgorithm = "AES-256-GCM";

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public int KeyVersion { get; private set; }
    public string Algorithm { get; private set; } = DefaultAlgorithm;
    public string Status { get; private set; } = EncryptionKeyStatus.Active;
    public string MasterKeyId { get; private set; } = default!;
    public string KeyFingerprint { get; private set; } = default!;
    public string ServerWrappedKey { get; private set; } = default!;
    public string? RecoveryWrappedKey { get; private set; }
    public string? RecoveryKdfSalt { get; private set; }
    public string? RecoveryKdfParams { get; private set; }
    public Guid CreatedByUserId { get; private set; }
    public string? CreatedByDeviceId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? RotatedByUserId { get; private set; }
    public DateTimeOffset? RotatedAt { get; private set; }
    public Guid? RevokedByUserId { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public string? RevocationReason { get; private set; }
    public uint RowVersion { get; private set; }

    private TenantEncryptionKey() { }

    public bool HasRecoveryWrapping =>
        !string.IsNullOrWhiteSpace(RecoveryWrappedKey)
        && !string.IsNullOrWhiteSpace(RecoveryKdfSalt)
        && !string.IsNullOrWhiteSpace(RecoveryKdfParams);

    public static TenantEncryptionKey CreateActive(
        Guid tenantId,
        int keyVersion,
        string masterKeyId,
        string keyFingerprint,
        string serverWrappedKey,
        Guid createdByUserId,
        string? createdByDeviceId,
        DateTimeOffset createdAt,
        string? recoveryWrappedKey = null,
        string? recoveryKdfSalt = null,
        string? recoveryKdfParams = null,
        string algorithm = DefaultAlgorithm)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (keyVersion < 1 || keyVersion > MaxKeyVersion)
            throw new DomainValidationException("encryption_key_version_exhausted", $"KeyVersion must be between 1 and {MaxKeyVersion}.");
        if (createdByUserId == Guid.Empty)
            throw new ArgumentException("CreatedByUserId is required.", nameof(createdByUserId));

        var key = new TenantEncryptionKey
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            KeyVersion = keyVersion,
            Algorithm = NormalizeRequired(algorithm, MaxAlgorithmLength, "Algorithm"),
            Status = EncryptionKeyStatus.Active,
            MasterKeyId = NormalizeRequired(masterKeyId, MaxMasterKeyIdLength, "MasterKeyId"),
            KeyFingerprint = NormalizeRequired(keyFingerprint, MaxFingerprintLength, "KeyFingerprint"),
            ServerWrappedKey = NormalizeRequired(serverWrappedKey, MaxWrappedKeyLength, "ServerWrappedKey"),
            CreatedByUserId = createdByUserId,
            CreatedByDeviceId = NormalizeOptional(createdByDeviceId, MaxDeviceIdLength, "CreatedByDeviceId"),
            CreatedAt = createdAt
        };

        if (recoveryWrappedKey is not null || recoveryKdfSalt is not null || recoveryKdfParams is not null)
        {
            key.SetRecoveryWrapping(recoveryWrappedKey, recoveryKdfSalt, recoveryKdfParams);
        }

        return key;
    }

    public static TenantEncryptionKey Rehydrate(
        Guid id,
        Guid tenantId,
        int keyVersion,
        string algorithm,
        string status,
        string masterKeyId,
        string keyFingerprint,
        string serverWrappedKey,
        string? recoveryWrappedKey,
        string? recoveryKdfSalt,
        string? recoveryKdfParams,
        Guid createdByUserId,
        string? createdByDeviceId,
        DateTimeOffset createdAt,
        Guid? rotatedByUserId,
        DateTimeOffset? rotatedAt,
        Guid? revokedByUserId,
        DateTimeOffset? revokedAt,
        string? revocationReason)
    {
        if (id == Guid.Empty)
            throw new DomainValidationException("invalid_encryption_key_record", "Key Id is required.");
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_encryption_key_record", "TenantId is required.");
        if (keyVersion < 1 || keyVersion > MaxKeyVersion)
            throw new DomainValidationException("encryption_key_version_exhausted", $"KeyVersion must be between 1 and {MaxKeyVersion}.");
        if (!EncryptionKeyStatus.TryNormalize(status, out var canonicalStatus))
            throw new DomainValidationException("invalid_encryption_key_record", $"Invalid encryption key status '{status}'.");
        if (createdByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_encryption_key_record", "CreatedByUserId is required.");

        if (canonicalStatus == EncryptionKeyStatus.Active
            && (rotatedByUserId.HasValue || rotatedAt.HasValue || revokedByUserId.HasValue || revokedAt.HasValue))
        {
            throw new DomainValidationException("invalid_encryption_key_record", "Active keys cannot retain rotation or revocation actor or timestamp evidence.");
        }
        if (canonicalStatus == EncryptionKeyStatus.Rotated
            && (!rotatedByUserId.HasValue || rotatedByUserId.Value == Guid.Empty || !rotatedAt.HasValue
                || revokedByUserId.HasValue || revokedAt.HasValue))
        {
            throw new DomainValidationException("invalid_encryption_key_record", "Rotated keys must retain rotation actor and timestamp without revocation evidence.");
        }
        if (canonicalStatus == EncryptionKeyStatus.Revoked
            && (!revokedByUserId.HasValue || revokedByUserId.Value == Guid.Empty || !revokedAt.HasValue))
        {
            throw new DomainValidationException("invalid_encryption_key_record", "Revoked keys must retain revocation actor and timestamp.");
        }

        var entity = new TenantEncryptionKey
        {
            Id = id,
            TenantId = tenantId,
            KeyVersion = keyVersion,
            Algorithm = NormalizeRequired(algorithm, MaxAlgorithmLength, "Algorithm"),
            Status = canonicalStatus,
            MasterKeyId = NormalizeRequired(masterKeyId, MaxMasterKeyIdLength, "MasterKeyId"),
            KeyFingerprint = NormalizeRequired(keyFingerprint, MaxFingerprintLength, "KeyFingerprint"),
            ServerWrappedKey = NormalizeRequired(serverWrappedKey, MaxWrappedKeyLength, "ServerWrappedKey"),
            CreatedByUserId = createdByUserId,
            CreatedByDeviceId = NormalizeOptional(createdByDeviceId, MaxDeviceIdLength, "CreatedByDeviceId"),
            CreatedAt = createdAt,
            RotatedByUserId = rotatedByUserId,
            RotatedAt = rotatedAt,
            RevokedByUserId = revokedByUserId,
            RevokedAt = revokedAt,
            RevocationReason = NormalizeOptional(revocationReason, MaxReasonLength, "RevocationReason")
        };

        if (recoveryWrappedKey is not null || recoveryKdfSalt is not null || recoveryKdfParams is not null)
        {
            entity.AssignRecoveryWrapping(recoveryWrappedKey, recoveryKdfSalt, recoveryKdfParams);
        }

        return entity;
    }

    public void RotateOut(Guid actorUserId, DateTimeOffset rotatedAt)
    {
        if (actorUserId == Guid.Empty)
            throw new ArgumentException("ActorUserId is required.", nameof(actorUserId));
        if (Status == EncryptionKeyStatus.Revoked)
            throw new DomainValidationException("encryption_key_revoked", "A revoked encryption key cannot be rotated.");
        if (Status == EncryptionKeyStatus.Rotated)
            throw new DomainValidationException("encryption_key_already_rotated", "This encryption key version is already rotated.");

        Status = EncryptionKeyStatus.Rotated;
        RotatedByUserId = actorUserId;
        RotatedAt = rotatedAt;
    }

    public void Revoke(Guid actorUserId, DateTimeOffset revokedAt, string? reason)
    {
        if (actorUserId == Guid.Empty)
            throw new ArgumentException("ActorUserId is required.", nameof(actorUserId));
        var normalizedReason = NormalizeOptional(reason, MaxReasonLength, "RevocationReason");
        if (Status == EncryptionKeyStatus.Revoked)
            throw new DomainValidationException("encryption_key_already_revoked", "This encryption key version is already revoked.");

        Status = EncryptionKeyStatus.Revoked;
        RevokedByUserId = actorUserId;
        RevokedAt = revokedAt;
        RevocationReason = normalizedReason;
    }

    public void SetRecoveryWrapping(string? wrappedKey, string? salt, string? kdfParams)
    {
        if (Status == EncryptionKeyStatus.Revoked)
            throw new DomainValidationException("encryption_key_revoked", "Cannot configure recovery wrapping on a revoked key version.");

        AssignRecoveryWrapping(wrappedKey, salt, kdfParams);
    }

    private void AssignRecoveryWrapping(string? wrappedKey, string? salt, string? kdfParams)
    {
        if (string.IsNullOrWhiteSpace(wrappedKey) || string.IsNullOrWhiteSpace(salt) || string.IsNullOrWhiteSpace(kdfParams))
            throw new DomainValidationException("invalid_encryption_key_record", "Recovery wrapped key, salt, and KDF parameters must all be provided together.");

        RecoveryWrappedKey = NormalizeRequired(wrappedKey, MaxWrappedKeyLength, "RecoveryWrappedKey");
        RecoveryKdfSalt = NormalizeRequired(salt, MaxSaltLength, "RecoveryKdfSalt");
        RecoveryKdfParams = NormalizeRequired(kdfParams, MaxKdfParamsLength, "RecoveryKdfParams");
    }

    public void RewrapServerKey(string newMasterKeyId, string newServerWrappedKey)
    {
        if (Status == EncryptionKeyStatus.Revoked)
            throw new DomainValidationException("encryption_key_revoked", "Cannot re-wrap a revoked encryption key.");

        MasterKeyId = NormalizeRequired(newMasterKeyId, MaxMasterKeyIdLength, "MasterKeyId");
        ServerWrappedKey = NormalizeRequired(newServerWrappedKey, MaxWrappedKeyLength, "ServerWrappedKey");
    }

    public void EnsureUsableForServerDecryption()
    {
        if (Status == EncryptionKeyStatus.Revoked)
            throw new DomainValidationException("encryption_key_revoked", $"Encryption key version {KeyVersion} has been revoked.");
    }

    private static string NormalizeRequired(string? value, int maxLength, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new DomainValidationException("invalid_encryption_key_record", $"{field} is required.");
        if (value.Contains('\0'))
            throw new DomainValidationException("invalid_encryption_key_record", $"{field} cannot contain NUL characters.");

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
            throw new DomainValidationException("invalid_encryption_key_record", $"{field} exceeds max length of {maxLength}.");

        return trimmed;
    }

    private static string? NormalizeOptional(string? value, int maxLength, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        if (value.Contains('\0'))
            throw new DomainValidationException("invalid_encryption_key_record", $"{field} cannot contain NUL characters.");

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
