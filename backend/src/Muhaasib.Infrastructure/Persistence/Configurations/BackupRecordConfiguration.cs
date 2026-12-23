using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Platform;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class BackupRecordConfiguration : IEntityTypeConfiguration<BackupRecord>
{
    public void Configure(EntityTypeBuilder<BackupRecord> builder)
    {
        builder.ToTable("backup_records", t =>
        {
            t.HasCheckConstraint("ck_backup_records_cadence", "cadence IN ('Daily','Weekly','Manual')");
            t.HasCheckConstraint("ck_backup_records_status", "status IN ('Succeeded','Failed')");
            t.HasCheckConstraint(
                "ck_backup_records_verification_status",
                "last_verification_status IS NULL OR last_verification_status IN ('Passed','Failed')");
            t.HasCheckConstraint("ck_backup_records_branch_count", "branch_count >= 0");
            t.HasCheckConstraint("ck_backup_records_size_bytes", "size_bytes IS NULL OR size_bytes >= 0");
            t.HasCheckConstraint(
                "ck_backup_records_succeeded_artifact",
                "(status = 'Succeeded' AND is_encrypted = true AND storage_bucket IS NOT NULL AND storage_key IS NOT NULL AND plaintext_sha256 IS NOT NULL AND ciphertext_sha256 IS NOT NULL AND encryption_key_version IS NOT NULL AND encryption_key_version >= 1) " +
                "OR (status = 'Failed')");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.Cadence).HasColumnName("cadence").HasMaxLength(BackupRecord.MaxCadenceLength).IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(BackupRecord.MaxStatusLength).IsRequired();
        builder.Property(x => x.TriggeredByUserId).HasColumnName("triggered_by_user_id");
        builder.Property(x => x.TriggeredByDeviceId).HasColumnName("triggered_by_device_id").HasMaxLength(BackupRecord.MaxDeviceIdLength);
        builder.Property(x => x.CorrelationId).HasColumnName("correlation_id").HasMaxLength(BackupRecord.MaxCorrelationIdLength);
        builder.Property(x => x.StartedAt).HasColumnName("started_at").IsRequired();
        builder.Property(x => x.CompletedAt).HasColumnName("completed_at").IsRequired();

        builder.Property(x => x.SchemaVersion).HasColumnName("schema_version").HasMaxLength(BackupRecord.MaxSchemaVersionLength).IsRequired();
        builder.Property(x => x.DbMigrationVersion).HasColumnName("db_migration_version").HasMaxLength(BackupRecord.MaxMigrationVersionLength).IsRequired();
        builder.Property(x => x.BusinessName).HasColumnName("business_name").HasMaxLength(BackupRecord.MaxBusinessNameLength).IsRequired();
        builder.Property(x => x.BranchCount).HasColumnName("branch_count").IsRequired();

        builder.Property(x => x.StorageBucket).HasColumnName("storage_bucket").HasMaxLength(BackupRecord.MaxStorageBucketLength);
        builder.Property(x => x.StorageKey).HasColumnName("storage_key").HasMaxLength(BackupRecord.MaxStorageKeyLength);
        builder.Property(x => x.PlaintextSha256).HasColumnName("plaintext_sha256").HasMaxLength(BackupRecord.MaxSha256Length);
        builder.Property(x => x.CiphertextSha256).HasColumnName("ciphertext_sha256").HasMaxLength(BackupRecord.MaxSha256Length);
        builder.Property(x => x.SizeBytes).HasColumnName("size_bytes");

        builder.Property(x => x.IsEncrypted).HasColumnName("is_encrypted").IsRequired();
        builder.Property(x => x.EncryptionKeyVersion).HasColumnName("encryption_key_version");
        builder.Property(x => x.EncryptionEnvelopeVersion).HasColumnName("encryption_envelope_version").HasMaxLength(BackupRecord.MaxEnvelopeVersionLength);
        builder.Property(x => x.HasRecoveryWrapping).HasColumnName("has_recovery_wrapping").IsRequired();

        builder.Property(x => x.LastVerifiedAt).HasColumnName("last_verified_at");
        builder.Property(x => x.LastVerificationStatus).HasColumnName("last_verification_status").HasMaxLength(BackupRecord.MaxVerificationStatusLength);
        builder.Property(x => x.LastVerificationSummary).HasColumnName("last_verification_summary").HasMaxLength(BackupRecord.MaxVerificationSummaryLength);

        builder.Property(x => x.FailureCode).HasColumnName("failure_code").HasMaxLength(BackupRecord.MaxFailureCodeLength);
        builder.Property(x => x.FailureMessage).HasColumnName("failure_message").HasMaxLength(BackupRecord.MaxFailureMessageLength);

        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => new { x.TenantId, x.CompletedAt })
            .HasDatabaseName("ix_backup_records_tenant_completed_at");
        builder.HasIndex(x => new { x.TenantId, x.Cadence, x.Status, x.CompletedAt })
            .HasDatabaseName("ix_backup_records_tenant_cadence_status");

        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(x => x.TenantId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
