using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class DeviceConfiguration : IEntityTypeConfiguration<Device>
{
    public void Configure(EntityTypeBuilder<Device> builder)
    {
        builder.ToTable("devices", t =>
        {
            t.HasCheckConstraint(
                "ck_devices_status",
                "status IN ('Pending','Approved','Rejected','Revoked')");
            t.HasCheckConstraint(
                "ck_devices_evidence",
                "(status = 'Pending' AND approved_by_user_id IS NULL AND approved_at IS NULL AND revoked_by_user_id IS NULL AND revoked_at IS NULL) " +
                "OR (status = 'Approved' AND approved_by_user_id IS NOT NULL AND approved_at IS NOT NULL AND revoked_by_user_id IS NULL AND revoked_at IS NULL) " +
                "OR (status IN ('Rejected','Revoked') AND revoked_by_user_id IS NOT NULL AND revoked_at IS NOT NULL)");
            t.HasCheckConstraint(
                "ck_devices_device_id",
                "char_length(btrim(device_id)) > 0");
            t.HasCheckConstraint(
                "ck_devices_friendly_name",
                "char_length(btrim(friendly_name)) > 0");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");

        builder.Property(x => x.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(x => x.DeviceId)
            .HasColumnName("device_id")
            .HasMaxLength(Device.MaxDeviceIdLength)
            .IsRequired();

        builder.Property(x => x.FriendlyName)
            .HasColumnName("friendly_name")
            .HasMaxLength(Device.MaxFriendlyNameLength)
            .IsRequired();

        builder.Property(x => x.Platform)
            .HasColumnName("platform")
            .HasMaxLength(Device.MaxPlatformLength)
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasMaxLength(32)
            .HasDefaultValue(DeviceStatus.Pending)
            .IsRequired();

        builder.Property(x => x.RequestedByUserId)
            .HasColumnName("requested_by_user_id")
            .IsRequired();

        builder.Property(x => x.EnrolledAt)
            .HasColumnName("enrolled_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Property(x => x.ApprovedByUserId)
            .HasColumnName("approved_by_user_id");

        builder.Property(x => x.ApprovedAt)
            .HasColumnName("approved_at");

        builder.Property(x => x.RevokedByUserId)
            .HasColumnName("revoked_by_user_id");

        builder.Property(x => x.RevokedAt)
            .HasColumnName("revoked_at");

        builder.Property(x => x.RevocationReason)
            .HasColumnName("revocation_reason")
            .HasMaxLength(Device.MaxReasonLength);

        builder.Property(x => x.RowVersion)
            .IsRowVersion();

        builder.HasIndex(x => new { x.TenantId, x.DeviceId })
            .IsUnique()
            .HasDatabaseName("ux_devices_tenant_device_id");

        builder.HasIndex(x => new { x.TenantId, x.Status, x.EnrolledAt })
            .HasDatabaseName("ix_devices_tenant_status_enrolled");

        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(x => x.TenantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.RequestedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.ApprovedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.RevokedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
