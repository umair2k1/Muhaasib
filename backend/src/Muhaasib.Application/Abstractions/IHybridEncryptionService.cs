namespace Muhaasib.Application.Abstractions;

public sealed record WrappedServerKey(
    string MasterKeyId,
    string WrappedKey,
    string KeyFingerprint);

public sealed record RecoveryWrappingBundle(
    string WrappedKey,
    string SaltBase64,
    string KdfParamsJson);

public sealed record EncryptedEnvelope(
    string EnvelopeVersion,
    string Algorithm,
    Guid TenantId,
    int KeyVersion,
    string PayloadKind,
    string KeyFingerprint,
    DateTimeOffset CreatedAt,
    string Nonce,
    string Tag,
    string Ciphertext,
    string ServerWrappedPayloadKey,
    string? RecoveryWrappedTenantKey = null,
    string? RecoveryKdfSalt = null,
    string? RecoveryKdfParams = null);

/// <summary>
/// Hybrid envelope cryptography service (§18.3): AES-256-GCM payload encryption with HKDF-SHA256
/// domain separation, server master-key wrapping, and Argon2id owner recovery wrapping.
/// </summary>
public interface IHybridEncryptionService
{
    byte[] GenerateKeyBytes();
    string ComputeKeyFingerprint(byte[] keyBytes);
    IReadOnlyList<string> ComputeIdempotencyCommitments(byte[] payload);
    WrappedServerKey WrapWithServerMasterKey(Guid tenantId, int keyVersion, byte[] tenantKey);
    byte[] UnwrapWithServerMasterKey(Guid tenantId, int keyVersion, string masterKeyId, string serverWrappedKey);
    RecoveryWrappingBundle WrapWithRecoveryPassphrase(Guid tenantId, int keyVersion, byte[] tenantKey, string recoveryPassphrase);
    byte[] UnwrapWithRecoveryPassphrase(Guid tenantId, int keyVersion, string recoveryWrappedKey, string saltBase64, string kdfParamsJson, string recoveryPassphrase);
    EncryptedEnvelope EncryptPayload(
        byte[] plaintext,
        Guid tenantId,
        int keyVersion,
        byte[] tenantKey,
        string keyFingerprint,
        string payloadKind,
        DateTimeOffset createdAt,
        RecoveryWrappingBundle? recoveryBundle = null);
    byte[] DecryptPayloadWithTenantKey(EncryptedEnvelope envelope, byte[] tenantKey);
    byte[] DecryptPayloadWithRecoveryPassphrase(EncryptedEnvelope envelope, string recoveryPassphrase);
}
