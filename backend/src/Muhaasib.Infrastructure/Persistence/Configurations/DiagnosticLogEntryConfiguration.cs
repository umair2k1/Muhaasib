using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class DiagnosticLogEntryConfiguration : IEntityTypeConfiguration<DiagnosticLogEntry>
{
    public void Configure(EntityTypeBuilder<DiagnosticLogEntry> builder)
    {
        builder.ToTable("diagnostic_log_entries", t =>
        {
            t.HasCheckConstraint("ck_diagnostic_log_entries_severity",
                "severity IN ('Verbose', 'Debug', 'Information', 'Warning', 'Error', 'Critical', 'Fatal')");
            t.HasCheckConstraint("ck_diagnostic_log_entries_retry_count",
                "retry_count IS NULL OR retry_count >= 0");
        });

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Id).HasColumnName("id");
        builder.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(e => e.OccurredAt).HasColumnName("occurred_at").IsRequired();
        builder.Property(e => e.Severity).HasColumnName("severity").HasMaxLength(16).IsRequired();
        builder.Property(e => e.CorrelationId).HasColumnName("correlation_id").HasMaxLength(64);
        builder.Property(e => e.OperationId).HasColumnName("operation_id").HasMaxLength(128);
        builder.Property(e => e.UserId).HasColumnName("user_id");
        builder.Property(e => e.DeviceId).HasColumnName("device_id").HasMaxLength(128);
        builder.Property(e => e.AppVersion).HasColumnName("app_version").HasMaxLength(64);
        builder.Property(e => e.BackendVersion).HasColumnName("backend_version").HasMaxLength(64);
        builder.Property(e => e.Module).HasColumnName("module").HasMaxLength(64);
        builder.Property(e => e.Action).HasColumnName("action").HasMaxLength(128);
        builder.Property(e => e.Endpoint).HasColumnName("endpoint").HasMaxLength(256);
        builder.Property(e => e.Method).HasColumnName("method").HasMaxLength(16);
        builder.Property(e => e.StatusCode).HasColumnName("status_code");
        builder.Property(e => e.ErrorCode).HasColumnName("error_code").HasMaxLength(128);
        builder.Property(e => e.SyncState).HasColumnName("sync_state").HasMaxLength(32);
        builder.Property(e => e.RetryCount).HasColumnName("retry_count");
        builder.Property(e => e.Message).HasColumnName("message").HasMaxLength(2000).IsRequired();
        builder.Property(e => e.Exception).HasColumnName("exception").HasMaxLength(2000);
        builder.Property(e => e.StackTrace).HasColumnName("stack_trace").HasMaxLength(8000);
        builder.Property(e => e.PropertiesJson).HasColumnName("properties").HasColumnType("jsonb");

        builder.HasIndex(e => new { e.TenantId, e.OccurredAt })
            .HasDatabaseName("ix_diag_log_tenant_occurred");

        builder.HasIndex(e => new { e.TenantId, e.CorrelationId })
            .HasDatabaseName("ix_diag_log_tenant_correlation")
            .HasFilter("correlation_id IS NOT NULL");

        builder.HasIndex(e => new { e.TenantId, e.OperationId })
            .HasDatabaseName("ix_diag_log_tenant_operation")
            .HasFilter("operation_id IS NOT NULL");

        builder.HasIndex(e => new { e.TenantId, e.DeviceId })
            .HasDatabaseName("ix_diag_log_tenant_device")
            .HasFilter("device_id IS NOT NULL");

        builder.HasIndex(e => new { e.TenantId, e.Module })
            .HasDatabaseName("ix_diag_log_tenant_module")
            .HasFilter("module IS NOT NULL");
    }
}
