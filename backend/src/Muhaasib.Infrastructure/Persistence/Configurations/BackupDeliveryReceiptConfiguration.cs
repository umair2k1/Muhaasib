using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Platform;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class BackupDeliveryReceiptConfiguration : IEntityTypeConfiguration<BackupDeliveryReceipt>
{
    public void Configure(EntityTypeBuilder<BackupDeliveryReceipt> builder)
    {
        builder.ToTable("backup_delivery_receipts");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.BackupRecordId).HasColumnName("backup_record_id").IsRequired();
        builder.Property(x => x.DeviceId).HasColumnName("device_id").HasMaxLength(BackupDeliveryReceipt.MaxDeviceIdLength).IsRequired();
        builder.Property(x => x.DownloadedByUserId).HasColumnName("downloaded_by_user_id").IsRequired();
        builder.Property(x => x.DownloadedAt).HasColumnName("downloaded_at").IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.BackupRecordId, x.DeviceId })
            .IsUnique()
            .HasDatabaseName("ux_backup_delivery_receipts_tenant_backup_device");

        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(x => x.TenantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<BackupRecord>()
            .WithMany()
            .HasForeignKey(x => x.BackupRecordId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
