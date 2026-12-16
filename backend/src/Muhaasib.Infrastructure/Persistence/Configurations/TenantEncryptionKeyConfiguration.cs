using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Security;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class TenantEncryptionKeyConfiguration : IEntityTypeConfiguration<TenantEncryptionKey>
{
    public void Configure(EntityTypeBuilder<TenantEncryptionKey> builder)
    {
        builder.ToTable("tenant_encryption_keys", t =>
        {
            t.HasCheckConstraint(
                "ck_tenant_encryption_keys_version",
                "key_version >= 1");
            t.HasCheckConstraint(
                "ck_tenant_encryption_keys_status",
                "status IN ('Active','Rotated','Revoked')");
            t.HasCheckConstraint(
                "ck_tenant_encryption_keys_recovery_tuple",
                "(recovery_wrapped_key IS NULL AND recovery_kdf_salt IS NULL AND recovery_kdf_params IS NULL) " +
                "OR (recovery_wrapped_key IS NOT NULL AND recovery_kdf_salt IS NOT NULL AND recovery_kdf_params IS NOT NULL)");
            t.HasCheckConstraint(
                "ck_tenant_encryption_keys_evidence",
                "(status = 'Active' AND rotated_by_user_id IS NULL AND rotated_at IS NULL AND revoked_by_user_id IS NULL AND revoked_at IS NULL) " +
                "OR (status = 'Rotated' AND rotated_by_user_id IS NOT NULL AND rotated_at IS NOT NULL AND revoked_by_user_id IS NULL AND revoked_at IS NULL) " +
                "OR (status = 'Revoked' AND revoked_by_user_id IS NOT NULL AND revoked_at IS NOT NULL)");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");

        builder.Property(x => x.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(x => x.KeyVersion)
            .HasColumnName("key_version")
            .IsRequired();

        builder.Property(x => x.Algorithm)
            .HasColumnName("algorithm")
            .HasMaxLength(TenantEncryptionKey.MaxAlgorithmLength)
            .HasDefaultValue(TenantEncryptionKey.DefaultAlgorithm)
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasMaxLength(32)
            .HasDefaultValue(EncryptionKeyStatus.Active)
            .IsRequired();

        builder.Property(x => x.MasterKeyId)
            .HasColumnName("master_key_id")
            .HasMaxLength(TenantEncryptionKey.MaxMasterKeyIdLength)
            .IsRequired();

        builder.Property(x => x.KeyFingerprint)
            .HasColumnName("key_fingerprint")
            .HasMaxLength(TenantEncryptionKey.MaxFingerprintLength)
            .IsRequired();

        builder.Property(x => x.ServerWrappedKey)
            .HasColumnName("server_wrapped_key")
            .HasMaxLength(TenantEncryptionKey.MaxWrappedKeyLength)
            .IsRequired();

        builder.Property(x => x.RecoveryWrappedKey)
            .HasColumnName("recovery_wrapped_key")
            .HasMaxLength(TenantEncryptionKey.MaxWrappedKeyLength);

        builder.Property(x => x.RecoveryKdfSalt)
            .HasColumnName("recovery_kdf_salt")
            .HasMaxLength(TenantEncryptionKey.MaxSaltLength);

        builder.Property(x => x.RecoveryKdfParams)
            .HasColumnName("recovery_kdf_params")
            .HasMaxLength(TenantEncryptionKey.MaxKdfParamsLength);

        builder.Property(x => x.CreatedByUserId)
            .HasColumnName("created_by_user_id")
            .IsRequired();

        builder.Property(x => x.CreatedByDeviceId)
            .HasColumnName("created_by_device_id")
            .HasMaxLength(TenantEncryptionKey.MaxDeviceIdLength);

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Property(x => x.RotatedByUserId)
            .HasColumnName("rotated_by_user_id");

        builder.Property(x => x.RotatedAt)
            .HasColumnName("rotated_at");

        builder.Property(x => x.RevokedByUserId)
            .HasColumnName("revoked_by_user_id");

        builder.Property(x => x.RevokedAt)
            .HasColumnName("revoked_at");

        builder.Property(x => x.RevocationReason)
            .HasColumnName("revocation_reason")
            .HasMaxLength(TenantEncryptionKey.MaxReasonLength);

        builder.Property(x => x.RowVersion)
            .IsRowVersion();

        builder.HasIndex(x => new { x.TenantId, x.KeyVersion })
            .IsUnique()
            .HasDatabaseName("ux_tenant_encryption_keys_tenant_version");

        builder.HasIndex(x => x.TenantId)
            .IsUnique()
            .HasFilter("status = 'Active'")
            .HasDatabaseName("ux_tenant_encryption_keys_one_active");

        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(x => x.TenantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.RotatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.RevokedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
