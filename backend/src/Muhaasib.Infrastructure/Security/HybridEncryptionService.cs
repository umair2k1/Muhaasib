using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Konscious.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Security;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Infrastructure.Security;

/// <summary>
/// Production hybrid envelope encryption implementation (§18.3):
/// AES-256-GCM authenticated encryption, HKDF-SHA256 tenant/version key derivation,
/// server master-key wrapping (supporting key rotation via MasterKeyId), and Argon2id owner recovery wrapping.
/// </summary>
public sealed class HybridEncryptionService : IHybridEncryptionService
{
    public const string CurrentEnvelopeVersion = "1.0";
    public const string DefaultAlgorithm = "AES-256-GCM";
    private const int KeySizeBytes = 32;
    private const int NonceSizeBytes = 12;
    private const int TagSizeBytes = 16;
    private const int SaltSizeBytes = 16;
    private const int Argon2Iterations = 3;
    private const int Argon2MemoryKb = 65536;
    private const int Argon2Parallelism = 4;

    private static readonly byte[] DevOnlyFallbackMasterKey =
        Encoding.UTF8.GetBytes("muhaasib-dev-only-master-key-change-in-production-32bytes!");

    private readonly IConfiguration _config;
    private readonly IHostEnvironment? _env;

    public HybridEncryptionService(IConfiguration config, IHostEnvironment? env = null)
    {
        _config = config;
        _env = env;
    }

    public byte[] GenerateKeyBytes() => RandomNumberGenerator.GetBytes(KeySizeBytes);

    public string ComputeKeyFingerprint(byte[] keyBytes)
    {
        if (keyBytes is null || keyBytes.Length != KeySizeBytes)
            throw new ArgumentException("Key must be 32 bytes (256 bits).", nameof(keyBytes));

        var tag = HMACSHA256.HashData(keyBytes, "muhaasib-key-fingerprint-v1"u8);
        return Convert.ToHexString(tag.AsSpan(0, 8));
    }

    public IReadOnlyList<string> ComputeIdempotencyCommitments(byte[] payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var commitments = new List<string>();
        var (_, activeKeyBytes) = ResolveActiveMasterKey();
        commitments.Add(ComputeSingleCommitment(activeKeyBytes, payload));

        var prevSection = _config.GetSection("Encryption:PreviousMasterKeys");
        foreach (var child in prevSection.GetChildren())
        {
            if (string.IsNullOrWhiteSpace(child.Value))
                continue;

            var prevKeyBytes = DecodeMasterKey(child.Value);
            var candidate = ComputeSingleCommitment(prevKeyBytes, payload);
            if (!commitments.Contains(candidate, StringComparer.Ordinal))
            {
                commitments.Add(candidate);
            }
        }

        return commitments;
    }

    private static string ComputeSingleCommitment(byte[] masterKeyBytes, byte[] payload)
    {
        var commitmentKey = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            masterKeyBytes,
            KeySizeBytes,
            "muhaasib-idempotency-salt-v1"u8.ToArray(),
            "muhaasib:idempotency-commitment:v1"u8.ToArray());
        try
        {
            return Convert.ToHexString(HMACSHA256.HashData(commitmentKey, payload));
        }
        finally
        {
            Array.Clear(masterKeyBytes);
            Array.Clear(commitmentKey);
        }
    }

    public WrappedServerKey WrapWithServerMasterKey(Guid tenantId, int keyVersion, byte[] tenantKey)
    {
        ValidateKeyBytes(tenantKey, nameof(tenantKey));
        var (masterKeyId, masterKeyBytes) = ResolveActiveMasterKey();
        var wrappingKey = DeriveServerWrappingKey(masterKeyBytes, tenantId, keyVersion, masterKeyId);
        try
        {
            var aad = BuildServerWrapAad(tenantId, keyVersion, masterKeyId);
            var sealedBlob = SealCompact(wrappingKey, tenantKey, aad);
            return new WrappedServerKey(masterKeyId, sealedBlob, ComputeKeyFingerprint(tenantKey));
        }
        finally
        {
            Array.Clear(masterKeyBytes);
            Array.Clear(wrappingKey);
        }
    }

    public byte[] UnwrapWithServerMasterKey(Guid tenantId, int keyVersion, string masterKeyId, string serverWrappedKey)
    {
        if (string.IsNullOrWhiteSpace(masterKeyId) || string.IsNullOrWhiteSpace(serverWrappedKey))
            throw new DomainException("encrypted_envelope_invalid", "Server wrapped key metadata is incomplete.");

        var masterKeyBytes = ResolveMasterKeyById(masterKeyId);
        var wrappingKey = DeriveServerWrappingKey(masterKeyBytes, tenantId, keyVersion, masterKeyId);
        try
        {
            var aad = BuildServerWrapAad(tenantId, keyVersion, masterKeyId);
            return UnsealCompact(wrappingKey, serverWrappedKey, aad, "encrypted_envelope_invalid", "Failed to unwrap tenant key with server master key.");
        }
        finally
        {
            Array.Clear(masterKeyBytes);
            Array.Clear(wrappingKey);
        }
    }

    public RecoveryWrappingBundle WrapWithRecoveryPassphrase(Guid tenantId, int keyVersion, byte[] tenantKey, string recoveryPassphrase)
    {
        ValidateKeyBytes(tenantKey, nameof(tenantKey));
        if (string.IsNullOrWhiteSpace(recoveryPassphrase))
            throw new DomainException("recovery_passphrase_invalid", "Recovery passphrase is required.");

        var salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        var kdfParams = new RecoveryKdfProfileValidator.Argon2Profile("argon2id", Argon2MemoryKb, Argon2Iterations, Argon2Parallelism);
        var kek = DeriveRecoveryKek(recoveryPassphrase, salt, kdfParams);
        try
        {
            var aad = BuildRecoveryWrapAad(tenantId, keyVersion);
            var wrapped = SealCompact(kek, tenantKey, aad);
            var kdfJson = JsonSerializer.Serialize(kdfParams);
            return new RecoveryWrappingBundle(wrapped, Convert.ToBase64String(salt), kdfJson);
        }
        finally
        {
            Array.Clear(kek);
        }
    }

    public byte[] UnwrapWithRecoveryPassphrase(
        Guid tenantId,
        int keyVersion,
        string recoveryWrappedKey,
        string saltBase64,
        string kdfParamsJson,
        string recoveryPassphrase)
    {
        if (string.IsNullOrWhiteSpace(recoveryPassphrase))
            throw new DomainException("recovery_passphrase_invalid", "Recovery passphrase is required.");

        if (!RecoveryKdfProfileValidator.TryParse(saltBase64, kdfParamsJson, out var salt, out var kdfParams))
        {
            throw new DomainException("encrypted_envelope_invalid", "Recovery key KDF metadata is malformed or exceeds supported bounds.");
        }

        var kek = DeriveRecoveryKek(recoveryPassphrase, salt, kdfParams);
        try
        {
            var aad = BuildRecoveryWrapAad(tenantId, keyVersion);
            return UnsealCompact(kek, recoveryWrappedKey, aad, "recovery_passphrase_invalid", "The recovery passphrase could not unwrap the encryption key.");
        }
        finally
        {
            Array.Clear(kek);
        }
    }

    public EncryptedEnvelope EncryptPayload(
        byte[] plaintext,
        Guid tenantId,
        int keyVersion,
        byte[] tenantKey,
        string keyFingerprint,
        string payloadKind,
        DateTimeOffset createdAt,
        RecoveryWrappingBundle? recoveryBundle = null)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        ValidateKeyBytes(tenantKey, nameof(tenantKey));
        if (tenantId == Guid.Empty)
            throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (keyVersion < 1)
            throw new ArgumentException("KeyVersion must be >= 1.", nameof(keyVersion));
        if (string.IsNullOrWhiteSpace(payloadKind))
            throw new ArgumentException("PayloadKind is required.", nameof(payloadKind));

        var payloadDek = GenerateKeyBytes();
        try
        {
            var keyWrapAad = BuildPayloadKeyWrapAad(tenantId, keyVersion, payloadKind, CurrentEnvelopeVersion);
            var wrappedPayloadDek = SealCompact(tenantKey, payloadDek, keyWrapAad);

            var nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
            var ciphertext = new byte[plaintext.Length];
            var tag = new byte[TagSizeBytes];
            var payloadAad = BuildPayloadAad(tenantId, keyVersion, payloadKind, CurrentEnvelopeVersion);

            using (var aes = new AesGcm(payloadDek, TagSizeBytes))
            {
                aes.Encrypt(nonce, plaintext, ciphertext, tag, payloadAad);
            }

            return new EncryptedEnvelope(
                CurrentEnvelopeVersion,
                DefaultAlgorithm,
                tenantId,
                keyVersion,
                payloadKind,
                keyFingerprint,
                createdAt,
                Convert.ToBase64String(nonce),
                Convert.ToBase64String(tag),
                Convert.ToBase64String(ciphertext),
                wrappedPayloadDek,
                recoveryBundle?.WrappedKey,
                recoveryBundle?.SaltBase64,
                recoveryBundle?.KdfParamsJson);
        }
        finally
        {
            Array.Clear(payloadDek);
        }
    }

    public byte[] DecryptPayloadWithTenantKey(EncryptedEnvelope envelope, byte[] tenantKey)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ValidateKeyBytes(tenantKey, nameof(tenantKey));
        ValidateEnvelopeMetadata(envelope);

        var keyWrapAad = BuildPayloadKeyWrapAad(envelope.TenantId, envelope.KeyVersion, envelope.PayloadKind, envelope.EnvelopeVersion);
        var payloadDek = UnsealCompact(
            tenantKey,
            envelope.ServerWrappedPayloadKey,
            keyWrapAad,
            "encrypted_envelope_invalid",
            "Encrypted envelope payload key could not be unwrapped.");

        try
        {
            var nonce = Convert.FromBase64String(envelope.Nonce);
            var tag = Convert.FromBase64String(envelope.Tag);
            var ciphertext = Convert.FromBase64String(envelope.Ciphertext);
            var plaintext = new byte[ciphertext.Length];
            var payloadAad = BuildPayloadAad(envelope.TenantId, envelope.KeyVersion, envelope.PayloadKind, envelope.EnvelopeVersion);

            using var aes = new AesGcm(payloadDek, TagSizeBytes);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, payloadAad);
            return plaintext;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            throw new DomainException("encrypted_envelope_invalid", "Encrypted envelope authentication failed or payload is corrupted.");
        }
        finally
        {
            Array.Clear(payloadDek);
        }
    }

    public byte[] DecryptPayloadWithRecoveryPassphrase(EncryptedEnvelope envelope, string recoveryPassphrase)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ValidateEnvelopeMetadata(envelope);

        if (string.IsNullOrWhiteSpace(envelope.RecoveryWrappedTenantKey)
            || string.IsNullOrWhiteSpace(envelope.RecoveryKdfSalt)
            || string.IsNullOrWhiteSpace(envelope.RecoveryKdfParams))
        {
            throw new DomainException("recovery_key_not_configured", "This encrypted envelope does not include an owner recovery key bundle.");
        }

        var tenantKey = UnwrapWithRecoveryPassphrase(
            envelope.TenantId,
            envelope.KeyVersion,
            envelope.RecoveryWrappedTenantKey,
            envelope.RecoveryKdfSalt,
            envelope.RecoveryKdfParams,
            recoveryPassphrase);

        try
        {
            return DecryptPayloadWithTenantKey(envelope, tenantKey);
        }
        finally
        {
            Array.Clear(tenantKey);
        }
    }

    private (string MasterKeyId, byte[] MasterKeyBytes) ResolveActiveMasterKey()
    {
        var masterKeyId = _config["Encryption:MasterKeyId"];
        if (string.IsNullOrWhiteSpace(masterKeyId))
            masterKeyId = "mk-v1";

        var configured = _config["Encryption:MasterKey"];
        if (!string.IsNullOrWhiteSpace(configured))
            return (masterKeyId.Trim(), DecodeMasterKey(configured));

        if (_env is null || _env.IsDevelopment())
        {
            var devCopy = new byte[DevOnlyFallbackMasterKey.Length];
            Array.Copy(DevOnlyFallbackMasterKey, devCopy, DevOnlyFallbackMasterKey.Length);
            return (masterKeyId.Trim(), devCopy);
        }

        throw new DomainException(
            "encryption_master_key_not_configured",
            "Encryption:MasterKey must be configured from environment or secret manager outside Development.");
    }

    private byte[] ResolveMasterKeyById(string masterKeyId)
    {
        var activeId = _config["Encryption:MasterKeyId"];
        if (string.IsNullOrWhiteSpace(activeId))
            activeId = "mk-v1";

        if (string.Equals(masterKeyId.Trim(), activeId.Trim(), StringComparison.Ordinal))
        {
            return ResolveActiveMasterKey().MasterKeyBytes;
        }

        var previous = _config[$"Encryption:PreviousMasterKeys:{masterKeyId.Trim()}"];
        if (!string.IsNullOrWhiteSpace(previous))
            return DecodeMasterKey(previous);

        throw new DomainException(
            "encryption_master_key_not_configured",
            $"Encryption master key '{masterKeyId}' is not available in configuration.");
    }

    private static byte[] DecodeMasterKey(string rawValue)
    {
        var trimmed = rawValue.Trim();
        byte[] rawBytes;
        try
        {
            rawBytes = Convert.FromBase64String(trimmed);
            if (rawBytes.Length >= KeySizeBytes)
                return rawBytes;
        }
        catch (FormatException)
        {
            // Fall through to UTF-8 secret handling if plain passphrase/secret string >= 32 bytes.
        }

        var utf8 = Encoding.UTF8.GetBytes(trimmed);
        if (utf8.Length < KeySizeBytes)
        {
            throw new DomainException(
                "encryption_master_key_not_configured",
                "Encryption:MasterKey must be at least 32 bytes (256 bits).");
        }

        return utf8;
    }

    private static byte[] DeriveServerWrappingKey(byte[] masterKey, Guid tenantId, int keyVersion, string masterKeyId)
    {
        var info = Encoding.UTF8.GetBytes($"muhaasib:master-wrap:v1:{tenantId:D}:{keyVersion}:{masterKeyId}");
        var salt = Encoding.UTF8.GetBytes("muhaasib-server-kek-salt-v1");
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, masterKey, KeySizeBytes, salt, info);
    }

    private static byte[] DeriveRecoveryKek(string recoveryPassphrase, byte[] salt, RecoveryKdfProfileValidator.Argon2Profile p)
    {
        using var argon2 = new Argon2id(Encoding.UTF8.GetBytes(recoveryPassphrase))
        {
            Salt = salt,
            MemorySize = p.MemoryKb,
            Iterations = p.Iterations,
            DegreeOfParallelism = p.Parallelism
        };
        return argon2.GetBytes(KeySizeBytes);
    }

    private static string SealCompact(byte[] key, byte[] plaintext, byte[] aad)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagSizeBytes];

        using (var aes = new AesGcm(key, TagSizeBytes))
        {
            aes.Encrypt(nonce, plaintext, ciphertext, tag, aad);
        }

        return $"{Convert.ToBase64String(nonce)}.{Convert.ToBase64String(ciphertext)}.{Convert.ToBase64String(tag)}";
    }

    private static byte[] UnsealCompact(byte[] key, string compactBlob, byte[] aad, string errorCode, string errorMessage)
    {
        try
        {
            var parts = compactBlob.Split('.');
            if (parts.Length != 3)
                throw new CryptographicException("Invalid compact sealed blob format.");

            var nonce = Convert.FromBase64String(parts[0]);
            var ciphertext = Convert.FromBase64String(parts[1]);
            var tag = Convert.FromBase64String(parts[2]);
            var plaintext = new byte[ciphertext.Length];

            using var aes = new AesGcm(key, TagSizeBytes);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, aad);
            return plaintext;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            throw new DomainException(errorCode, errorMessage);
        }
    }

    private static void ValidateKeyBytes(byte[] keyBytes, string paramName)
    {
        if (keyBytes is null || keyBytes.Length != KeySizeBytes)
            throw new ArgumentException("Key must be 32 bytes (256 bits).", paramName);
    }

    private static void ValidateEnvelopeMetadata(EncryptedEnvelope envelope)
    {
        if (!string.Equals(envelope.EnvelopeVersion, CurrentEnvelopeVersion, StringComparison.Ordinal)
            || !string.Equals(envelope.Algorithm, DefaultAlgorithm, StringComparison.Ordinal)
            || envelope.TenantId == Guid.Empty
            || envelope.KeyVersion < 1
            || string.IsNullOrWhiteSpace(envelope.PayloadKind)
            || string.IsNullOrWhiteSpace(envelope.Nonce)
            || string.IsNullOrWhiteSpace(envelope.Tag)
            || envelope.Ciphertext is null
            || string.IsNullOrWhiteSpace(envelope.ServerWrappedPayloadKey))
        {
            throw new DomainException("encrypted_envelope_invalid", "Encrypted envelope metadata is missing or unsupported.");
        }
    }

    private static byte[] BuildServerWrapAad(Guid tenantId, int keyVersion, string masterKeyId) =>
        Encoding.UTF8.GetBytes($"wrap:server:{tenantId:D}:{keyVersion}:{masterKeyId}");

    private static byte[] BuildRecoveryWrapAad(Guid tenantId, int keyVersion) =>
        Encoding.UTF8.GetBytes($"wrap:recovery:{tenantId:D}:{keyVersion}");

    private static byte[] BuildPayloadKeyWrapAad(Guid tenantId, int keyVersion, string payloadKind, string envelopeVersion) =>
        Encoding.UTF8.GetBytes($"wrap:payload:{tenantId:D}:{keyVersion}:{payloadKind}:{envelopeVersion}");

    private static byte[] BuildPayloadAad(Guid tenantId, int keyVersion, string payloadKind, string envelopeVersion) =>
        Encoding.UTF8.GetBytes($"payload:{tenantId:D}:{keyVersion}:{payloadKind}:{envelopeVersion}");
}
