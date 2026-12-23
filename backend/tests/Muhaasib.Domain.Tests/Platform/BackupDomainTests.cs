using System.Text.Json;
using FluentAssertions;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Application.Platform.Backups;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Domain.Tests.Platform;

public class BackupDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
    private static readonly string ValidShaA = new('a', 64);
    private static readonly string ValidShaB = new('b', 64);

    [Theory]
    [InlineData("daily", "Daily")]
    [InlineData("WEEKLY", "Weekly")]
    [InlineData(" Manual ", "Manual")]
    public void BackupCadence_Normalize_CanonicalizesSupportedValues(string input, string expected)
    {
        BackupCadence.Normalize(input).Should().Be(expected);
    }

    [Fact]
    public void BackupCadence_Normalize_RejectsUnsupportedValue()
    {
        var act = () => BackupCadence.Normalize("hourly");
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void BackupRecord_CreateSucceeded_EnforcesSha256AndStoresIntegrityMetadata()
    {
        var tenantId = Guid.NewGuid();
        var record = BackupRecord.CreateSucceeded(
            tenantId, "daily", "2.0", "20261223114609_062_AutomatedEncryptedBackups",
            "Shop One", 2, "muhaasib-backups", $"{tenantId:D}/daily/b.envelope.json",
            ValidShaA.ToUpperInvariant(), ValidShaB, 4096, 1, "1.0", true,
            Now, Now.AddSeconds(5));

        record.Status.Should().Be(BackupStatus.Succeeded);
        record.IsEncrypted.Should().BeTrue();
        record.PlaintextSha256.Should().Be(ValidShaA);
        record.CiphertextSha256.Should().Be(ValidShaB);
        record.HasRecoveryWrapping.Should().BeTrue();

        var badShaAct = () => BackupRecord.CreateSucceeded(
            tenantId, "daily", "2.0", "062", "Shop One", 1,
            "muhaasib-backups", "k", "not-a-sha", ValidShaB, 100, 1, "1.0", false, Now, Now);
        badShaAct.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_backup_record");
    }

    [Fact]
    public void BackupRecord_CreateFailed_ScrubsSecretsAndBlocksVerificationRecording()
    {
        var record = BackupRecord.CreateFailed(
            Guid.NewGuid(), "weekly", "2.0", "062", "Shop One", 1,
            "backup_failed",
            "Crash with postgres://user:SuperSecretPass@db/main and Bearer eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.sig",
            Now, Now.AddSeconds(1));

        record.Status.Should().Be(BackupStatus.Failed);
        record.IsEncrypted.Should().BeFalse();
        record.FailureMessage.Should().NotContain("SuperSecretPass");
        record.FailureMessage.Should().NotContain("eyJhbGciOiJIUzI1NiJ9");

        var verifyAct = () => record.RecordVerificationResult(BackupVerificationStatus.Passed, "ok", Now);
        verifyAct.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("backup_not_downloadable");
    }

    [Fact]
    public void BackupAlert_ScrubsSecrets_AndRejectsDoubleAcknowledge()
    {
        var alert = BackupAlert.Create(
            Guid.NewGuid(), Guid.NewGuid(), BackupAlertSeverity.Critical, "backup_failed",
            "backup_key=my-super-secret-value failed", Now);

        alert.IsAcknowledged.Should().BeFalse();
        alert.Message.Should().NotContain("my-super-secret-value");

        var userId = Guid.NewGuid();
        alert.Acknowledge(userId, "dev-owner-1", Now.AddMinutes(5));
        alert.IsAcknowledged.Should().BeTrue();
        alert.AcknowledgedByUserId.Should().Be(userId);
        alert.AcknowledgedByDeviceId.Should().Be("dev-owner-1");

        var secondAct = () => alert.Acknowledge(userId, "dev-owner-1", Now.AddMinutes(6));
        secondAct.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("backup_alert_already_acknowledged");
    }

    [Fact]
    public void BackupDeliveryReceipt_RequiresNonEmptyDeviceId()
    {
        var act = () => BackupDeliveryReceipt.Create(Guid.NewGuid(), Guid.NewGuid(), "   ", Guid.NewGuid(), Now);
        act.Should().Throw<DomainValidationException>()
            .Which.Code.Should().Be("invalid_backup_delivery");
    }

    [Fact]
    public void BackupPackageHelper_ValidatesSchemaMigrationTenantAndChecksum()
    {
        var tenantId = Guid.NewGuid();
        var backup = CreateEmptyBackup(tenantId, "2.0");
        var bodyHash = BackupPackageHelper.ComputeSha256Hex(BackupPackageHelper.SerializeBackupDto(backup));
        var metadata = new BackupIntegrityMetadata(
            "2.0", "20261223114609_062_AutomatedEncryptedBackups", tenantId, "Test Shop", 1, Now, BackupCadence.Daily, bodyHash);
        var pkg = new BackupPackageDto(BackupConstants.PackageFormatVersion, metadata, backup);
        var bytes = BackupPackageHelper.SerializePackage(pkg);

        var known = new HashSet<string>(StringComparer.Ordinal) { "20261223114609_062_AutomatedEncryptedBackups" };

        var (parsedBackup, parsedMeta, rawBackupBytes, errCode, _) = BackupPackageHelper.TryParseBackupJson(bytes);
        errCode.Should().BeNull();
        parsedBackup.Should().NotBeNull();
        parsedMeta.Should().NotBeNull();

        BackupPackageHelper.ValidatePackage(parsedBackup!, parsedMeta, known, tenantId, rawBackupBytes: rawBackupBytes).IsValid.Should().BeTrue();

        // Schema mismatch
        var badSchema = BackupPackageHelper.ValidatePackage(
            parsedBackup! with { SchemaVersion = "9.9" }, parsedMeta, known, tenantId);
        badSchema.IsValid.Should().BeFalse();
        badSchema.ErrorCode.Should().Be("backup_schema_mismatch");

        // Migration mismatch
        var badMig = BackupPackageHelper.ValidatePackage(
            parsedBackup!, parsedMeta! with { DbMigrationVersion = "99999999999999_999_Future" }, known, tenantId);
        badMig.IsValid.Should().BeFalse();
        badMig.ErrorCode.Should().Be("backup_migration_mismatch");

        // Checksum mismatch (tampered payload)
        var badHash = BackupPackageHelper.ValidatePackage(
            parsedBackup!, parsedMeta! with { PlaintextSha256 = ValidShaA }, known, tenantId);
        badHash.IsValid.Should().BeFalse();
        badHash.ErrorCode.Should().Be("backup_integrity_check_failed");

        // Cross-tenant mismatch
        var crossTenant = BackupPackageHelper.ValidatePackage(
            parsedBackup!, parsedMeta, known, Guid.NewGuid());
        crossTenant.IsValid.Should().BeFalse();
        crossTenant.ErrorCode.Should().Be("cross_tenant_restore_not_allowed");
    }

    [Fact]
    public void BackupPackageHelper_SupportsLegacyRawTenantBackupDto_AndRejectsMalformedJson()
    {
        var tenantId = Guid.NewGuid();
        var raw = BackupPackageHelper.SerializeBackupDto(CreateEmptyBackup(tenantId, "2.0"));
        var (parsed, meta, _, errCode, _) = BackupPackageHelper.TryParseBackupJson(raw);
        errCode.Should().BeNull();
        parsed.Should().NotBeNull();
        meta.Should().BeNull();

        var (_, _, _, badCode, _) = BackupPackageHelper.TryParseBackupJson("{not json"u8);
        badCode.Should().Be("backup_integrity_check_failed");
    }

    private static TenantBackupDto CreateEmptyBackup(Guid tenantId, string schemaVersion) => new(
        schemaVersion, Now, tenantId,
        new { id = tenantId }, [], [],
        [], [], [], [], [],
        [], [], [], [], [],
        [], [], [],
        [], [],
        [], [], [],
        [], [],
        [],
        [], []);
}
