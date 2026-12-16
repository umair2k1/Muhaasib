namespace Muhaasib.Application.Security;

public sealed record TenantEncryptionKeyDto(
    Guid Id,
    int KeyVersion,
    string Algorithm,
    string Status,
    string MasterKeyId,
    string KeyFingerprint,
    bool HasRecoveryKey,
    Guid CreatedByUserId,
    string? CreatedByDeviceId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? RotatedAt,
    DateTimeOffset? RevokedAt,
    string? RevocationReason,
    uint RowVersion);

public sealed record RevokeTenantKeyResult(
    TenantEncryptionKeyDto RevokedKey,
    TenantEncryptionKeyDto? ReplacementActiveKey);

public sealed record RecoveryVerificationResult(
    bool Verified,
    int KeyVersion,
    string KeyFingerprint);
