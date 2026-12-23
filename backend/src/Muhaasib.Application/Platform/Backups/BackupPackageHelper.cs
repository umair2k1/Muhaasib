using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Muhaasib.Application.Platform.BackupExport;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Application.Platform.Backups;

public static class BackupPackageHelper
{
    private static readonly JsonSerializerOptions ReadJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly JsonSerializerOptions WriteJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public static string ComputeSha256Hex(byte[] bytes)
        => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static byte[] SerializePackage(BackupPackageDto package)
        => JsonSerializer.SerializeToUtf8Bytes(package, WriteJsonOptions);

    public static byte[] SerializeBackupDto(TenantBackupDto backup)
        => JsonSerializer.SerializeToUtf8Bytes(backup, WriteJsonOptions);

    /// <summary>
    /// Parses either a §19 <see cref="BackupPackageDto"/> (metadata + backup) or a legacy raw
    /// <see cref="TenantBackupDto"/> JSON payload so CLI recovery stays compatible with both formats.
    /// </summary>
    public static (TenantBackupDto? Backup, BackupIntegrityMetadata? Metadata, byte[]? RawBackupBytes, string? ErrorCode, string? ErrorMessage)
        TryParseBackupJson(ReadOnlySpan<byte> utf8Json)
    {
        try
        {
            using var doc = JsonDocument.Parse(utf8Json.ToArray());
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return (null, null, null, "backup_integrity_check_failed", "Backup JSON root must be an object.");

            var hasPackageFields =
                doc.RootElement.TryGetProperty("metadata", out _) ||
                doc.RootElement.TryGetProperty("Metadata", out _);

            if (hasPackageFields &&
                (doc.RootElement.TryGetProperty("backup", out var backupEl) || doc.RootElement.TryGetProperty("Backup", out backupEl)))
            {
                var pkg = JsonSerializer.Deserialize<BackupPackageDto>(utf8Json, ReadJsonOptions);
                if (pkg?.Backup is null || pkg.Metadata is null)
                    return (null, null, null, "backup_integrity_check_failed", "Backup package is missing metadata or backup body.");

                var rawBackupBytes = Encoding.UTF8.GetBytes(backupEl.GetRawText());
                return (pkg.Backup, pkg.Metadata, rawBackupBytes, null, null);
            }

            var raw = JsonSerializer.Deserialize<TenantBackupDto>(utf8Json, ReadJsonOptions);
            if (raw is null)
                return (null, null, null, "backup_integrity_check_failed", "Failed to deserialize backup JSON.");

            return (raw, null, utf8Json.ToArray(), null, null);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return (null, null, null, "backup_integrity_check_failed", $"Backup JSON is malformed: {ex.Message}");
        }
    }

    /// <summary>
    /// Validates backup integrity metadata, schema version, tenant identity, optional migration version,
    /// and canonical payload checksum before touching a database.
    /// </summary>
    public static BackupValidationResultDto ValidatePackage(
        TenantBackupDto backup,
        BackupIntegrityMetadata? metadata,
        IReadOnlySet<string>? knownMigrations = null,
        Guid? expectedTenantId = null,
        int? encryptionKeyVersion = null,
        bool hasRecoveryWrapping = false,
        byte[]? rawBackupBytes = null)
    {
        if (!BackupConstants.IsSupportedSchemaVersion(backup.SchemaVersion))
        {
            return new BackupValidationResultDto(
                false,
                "backup_schema_mismatch",
                $"Unsupported backup schema version '{backup.SchemaVersion}'. Supported versions: {BackupConstants.LegacySchemaVersion}, {BackupConstants.CurrentSchemaVersion}.",
                metadata,
                encryptionKeyVersion,
                hasRecoveryWrapping);
        }

        if (expectedTenantId.HasValue && backup.TenantId != expectedTenantId.Value)
        {
            return new BackupValidationResultDto(
                false,
                "cross_tenant_restore_not_allowed",
                $"Backup belongs to tenant {backup.TenantId}, expected {expectedTenantId.Value}.",
                metadata,
                encryptionKeyVersion,
                hasRecoveryWrapping);
        }

        if (metadata is not null)
        {
            if (!string.Equals(metadata.SchemaVersion, backup.SchemaVersion, StringComparison.Ordinal))
            {
                return new BackupValidationResultDto(
                    false,
                    "backup_schema_mismatch",
                    $"Integrity metadata schema version '{metadata.SchemaVersion}' does not match backup body '{backup.SchemaVersion}'.",
                    metadata,
                    encryptionKeyVersion,
                    hasRecoveryWrapping);
            }

            if (metadata.TenantId != backup.TenantId)
            {
                return new BackupValidationResultDto(
                    false,
                    "backup_integrity_check_failed",
                    $"Integrity metadata tenant ID '{metadata.TenantId}' does not match backup body '{backup.TenantId}'.",
                    metadata,
                    encryptionKeyVersion,
                    hasRecoveryWrapping);
            }

            var bytesToHash = rawBackupBytes ?? SerializeBackupDto(backup);
            var actualBodyHash = ComputeSha256Hex(bytesToHash);
            if (!string.Equals(actualBodyHash, metadata.PlaintextSha256, StringComparison.OrdinalIgnoreCase))
            {
                return new BackupValidationResultDto(
                    false,
                    "backup_integrity_check_failed",
                    "Backup payload SHA-256 checksum does not match integrity metadata.",
                    metadata,
                    encryptionKeyVersion,
                    hasRecoveryWrapping);
            }

            if (knownMigrations is not null && knownMigrations.Count > 0)
            {
                if (string.IsNullOrWhiteSpace(metadata.DbMigrationVersion)
                    || !knownMigrations.Contains(metadata.DbMigrationVersion))
                {
                    return new BackupValidationResultDto(
                        false,
                        "backup_migration_mismatch",
                        $"Backup database migration version '{metadata.DbMigrationVersion}' is not known/applied on this server. Aborting before modifying live data.",
                        metadata,
                        encryptionKeyVersion,
                        hasRecoveryWrapping);
                }
            }
        }

        return new BackupValidationResultDto(
            true,
            null,
            null,
            metadata,
            encryptionKeyVersion,
            hasRecoveryWrapping);
    }

    public static BackupRecordDto ToDto(
        BackupRecord r,
        bool downloadedByCurrentDevice,
        int deliveredDeviceCount) => new(
        r.Id,
        r.Cadence,
        r.Status,
        r.TriggeredByUserId,
        r.TriggeredByDeviceId,
        r.CorrelationId,
        r.StartedAt,
        r.CompletedAt,
        r.SchemaVersion,
        r.DbMigrationVersion,
        r.BusinessName,
        r.BranchCount,
        r.PlaintextSha256,
        r.CiphertextSha256,
        r.SizeBytes,
        r.IsEncrypted,
        r.EncryptionKeyVersion,
        r.EncryptionEnvelopeVersion,
        r.HasRecoveryWrapping,
        r.LastVerifiedAt,
        r.LastVerificationStatus,
        r.LastVerificationSummary,
        r.FailureCode,
        r.FailureMessage,
        downloadedByCurrentDevice,
        deliveredDeviceCount);

    public static BackupAlertDto ToDto(BackupAlert a) => new(
        a.Id,
        a.BackupRecordId,
        a.Severity,
        a.AlertType,
        a.Message,
        a.CorrelationId,
        a.OccurredAt,
        a.AcknowledgedAt,
        a.AcknowledgedByUserId,
        a.AcknowledgedByDeviceId);
}
