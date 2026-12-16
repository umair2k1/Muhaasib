using FluentAssertions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Security;

namespace Muhaasib.Domain.Tests.Security;

public class TenantEncryptionKeyTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateActive_RotateOut_Revoke_EnforcesLifecycleTransitions()
    {
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var key = TenantEncryptionKey.CreateActive(
            tenantId,
            keyVersion: 1,
            masterKeyId: "mk-v1",
            keyFingerprint: "ABCDEF1234567890",
            serverWrappedKey: "wrapped-blob-v1",
            createdByUserId: userId,
            createdByDeviceId: "web-owner-1",
            createdAt: BaseTime);

        key.Status.Should().Be(EncryptionKeyStatus.Active);
        key.HasRecoveryWrapping.Should().BeFalse();

        key.SetRecoveryWrapping("rec-blob", "c2FsdA==", "{\"alg\":\"argon2id\"}");
        key.HasRecoveryWrapping.Should().BeTrue();
        key.EnsureUsableForServerDecryption();

        key.RotateOut(userId, BaseTime.AddHours(1));
        key.Status.Should().Be(EncryptionKeyStatus.Rotated);
        key.RotatedByUserId.Should().Be(userId);
        key.RotatedAt.Should().Be(BaseTime.AddHours(1));
        key.EnsureUsableForServerDecryption();

        var doubleRotate = () => key.RotateOut(userId, BaseTime.AddHours(2));
        doubleRotate.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "encryption_key_already_rotated");

        key.Revoke(userId, BaseTime.AddHours(3), "Owner device lost");
        key.Status.Should().Be(EncryptionKeyStatus.Revoked);
        key.RevocationReason.Should().Be("Owner device lost");

        var useRevoked = () => key.EnsureUsableForServerDecryption();
        useRevoked.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "encryption_key_revoked");

        var doubleRevoke = () => key.Revoke(userId, BaseTime.AddHours(4), "Again");
        doubleRevoke.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "encryption_key_already_revoked");
    }

    [Fact]
    public void SetRecoveryWrapping_IncompleteTupleOrRevokedKey_ThrowsDomainValidationException()
    {
        var userId = Guid.NewGuid();
        var key = TenantEncryptionKey.CreateActive(
            Guid.NewGuid(),
            1,
            "mk-v1",
            "0123456789ABCDEF",
            "wrapped",
            userId,
            null,
            BaseTime);

        var partial = () => key.SetRecoveryWrapping("blob", null, "{\"alg\":\"argon2id\"}");
        partial.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_encryption_key_record");

        key.Revoke(userId, BaseTime.AddMinutes(5), "Compromised");
        var onRevoked = () => key.SetRecoveryWrapping("blob", "salt", "params");
        onRevoked.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "encryption_key_revoked");
    }

    [Fact]
    public void Rehydrate_InvalidEvidence_ThrowsDomainValidationException()
    {
        var act = () => TenantEncryptionKey.Rehydrate(
            Guid.NewGuid(),
            Guid.NewGuid(),
            1,
            TenantEncryptionKey.DefaultAlgorithm,
            EncryptionKeyStatus.Revoked,
            "mk-v1",
            "0123456789ABCDEF",
            "wrapped",
            null,
            null,
            null,
            Guid.NewGuid(),
            null,
            BaseTime,
            null,
            null,
            null,
            null,
            "Missing actor and timestamp");

        act.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_encryption_key_record");
    }

    [Fact]
    public void Rehydrate_AllowsRevokedKeyWithRecoveryWrapping_AndRejectsInvalidActorsNulAndExhaustedVersion()
    {
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var revokedWithRecovery = TenantEncryptionKey.Rehydrate(
            Guid.NewGuid(),
            tenantId,
            1,
            TenantEncryptionKey.DefaultAlgorithm,
            EncryptionKeyStatus.Revoked,
            "mk-v1",
            "0123456789ABCDEF",
            "wrapped",
            "rec-wrapped",
            "c2FsdA==",
            "{\"alg\":\"argon2id\",\"memoryKb\":65536,\"iterations\":3,\"parallelism\":4}",
            userId,
            "web-owner-1",
            BaseTime,
            null,
            null,
            userId,
            BaseTime.AddHours(2),
            "Compromised laptop");

        revokedWithRecovery.Status.Should().Be(EncryptionKeyStatus.Revoked);
        revokedWithRecovery.HasRecoveryWrapping.Should().BeTrue();

        var mutateRevoked = () => revokedWithRecovery.SetRecoveryWrapping("new", "c2FsdA==", "{}");
        mutateRevoked.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "encryption_key_revoked");

        var activeWithActor = () => TenantEncryptionKey.Rehydrate(
            Guid.NewGuid(),
            tenantId,
            2,
            TenantEncryptionKey.DefaultAlgorithm,
            EncryptionKeyStatus.Active,
            "mk-v1",
            "0123456789ABCDEF",
            "wrapped",
            null,
            null,
            null,
            userId,
            null,
            BaseTime,
            userId,
            null,
            null,
            null,
            null);
        activeWithActor.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_encryption_key_record");

        var activeKey = TenantEncryptionKey.CreateActive(
            tenantId, 2, "mk-v1", "0123456789ABCDEF", "wrapped", userId, null, BaseTime);
        var nulReason = () => activeKey.Revoke(userId, BaseTime.AddMinutes(1), "bad\0reason");
        nulReason.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "invalid_encryption_key_record");
        activeKey.Status.Should().Be(EncryptionKeyStatus.Active);

        var exhaustedVersion = () => TenantEncryptionKey.Rehydrate(
            Guid.NewGuid(),
            tenantId,
            int.MaxValue,
            TenantEncryptionKey.DefaultAlgorithm,
            EncryptionKeyStatus.Active,
            "mk-v1",
            "0123456789ABCDEF",
            "wrapped",
            null,
            null,
            null,
            userId,
            null,
            BaseTime,
            null,
            null,
            null,
            null,
            null);
        exhaustedVersion.Should().Throw<DomainValidationException>()
            .Where(e => e.Code == "encryption_key_version_exhausted");
    }
}
