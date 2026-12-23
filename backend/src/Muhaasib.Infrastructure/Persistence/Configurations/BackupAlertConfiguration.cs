using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Platform;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class BackupAlertConfiguration : IEntityTypeConfiguration<BackupAlert>
{
    public void Configure(EntityTypeBuilder<BackupAlert> builder)
    {
        builder.ToTable("backup_alerts", t =>
        {
            t.HasCheckConstraint("ck_backup_alerts_severity", "severity IN ('Warning','Critical')");
            t.HasCheckConstraint(
                "ck_backup_alerts_ack_tuple",
                "(acknowledged_at IS NULL AND acknowledged_by_user_id IS NULL) OR (acknowledged_at IS NOT NULL AND acknowledged_by_user_id IS NOT NULL)");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.BackupRecordId).HasColumnName("backup_record_id");
        builder.Property(x => x.Severity).HasColumnName("severity").HasMaxLength(BackupAlert.MaxSeverityLength).IsRequired();
        builder.Property(x => x.AlertType).HasColumnName("alert_type").HasMaxLength(BackupAlert.MaxAlertTypeLength).IsRequired();
        builder.Property(x => x.Message).HasColumnName("message").HasMaxLength(BackupAlert.MaxMessageLength).IsRequired();
        builder.Property(x => x.CorrelationId).HasColumnName("correlation_id").HasMaxLength(BackupAlert.MaxCorrelationIdLength);
        builder.Property(x => x.OccurredAt).HasColumnName("occurred_at").IsRequired();

        builder.Property(x => x.AcknowledgedAt).HasColumnName("acknowledged_at");
        builder.Property(x => x.AcknowledgedByUserId).HasColumnName("acknowledged_by_user_id");
        builder.Property(x => x.AcknowledgedByDeviceId).HasColumnName("acknowledged_by_device_id").HasMaxLength(BackupAlert.MaxDeviceIdLength);

        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => new { x.TenantId, x.OccurredAt })
            .HasDatabaseName("ix_backup_alerts_tenant_occurred_at");
        builder.HasIndex(x => new { x.TenantId, x.AcknowledgedAt })
            .HasFilter("acknowledged_at IS NULL")
            .HasDatabaseName("ix_backup_alerts_tenant_unacked");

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
