using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class ClientDiagnosticReportConfiguration : IEntityTypeConfiguration<ClientDiagnosticReport>
{
    public void Configure(EntityTypeBuilder<ClientDiagnosticReport> builder)
    {
        builder.ToTable("client_diagnostic_reports", t =>
        {
            t.HasCheckConstraint("ck_client_diagnostic_reports_severity",
                "severity IN ('Warning', 'Error', 'Critical', 'Fatal')");
            t.HasCheckConstraint("ck_client_diagnostic_reports_retry_count",
                "retry_count IS NULL OR retry_count >= 0");
        });

        builder.HasKey(r => r.Id);

        builder.Property(r => r.Id)
            .HasColumnName("id");

        builder.Property(r => r.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(r => r.BranchId)
            .HasColumnName("branch_id");

        builder.Property(r => r.UserId)
            .HasColumnName("user_id");

        builder.Property(r => r.DeviceId)
            .HasColumnName("device_id")
            .HasMaxLength(128);

        builder.Property(r => r.CorrelationId)
            .HasColumnName("correlation_id")
            .HasMaxLength(64);

        builder.Property(r => r.OperationId)
            .HasColumnName("operation_id")
            .HasMaxLength(128);

        builder.Property(r => r.Severity)
            .HasColumnName("severity")
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(r => r.Category)
            .HasColumnName("category")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(r => r.Module)
            .HasColumnName("module")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(r => r.Action)
            .HasColumnName("action")
            .HasMaxLength(128);

        builder.Property(r => r.AppVersion)
            .HasColumnName("app_version")
            .HasMaxLength(64);

        builder.Property(r => r.ErrorCode)
            .HasColumnName("error_code")
            .HasMaxLength(128);

        builder.Property(r => r.Message)
            .HasColumnName("message")
            .HasMaxLength(2000)
            .IsRequired();

        builder.Property(r => r.StackTrace)
            .HasColumnName("stack_trace")
            .HasMaxLength(8000);

        builder.Property(r => r.SyncState)
            .HasColumnName("sync_state")
            .HasMaxLength(32);

        builder.Property(r => r.RetryCount)
            .HasColumnName("retry_count");

        builder.Property(r => r.MetadataJson)
            .HasColumnName("metadata")
            .HasColumnType("jsonb");

        builder.Property(r => r.OccurredAt)
            .HasColumnName("occurred_at")
            .IsRequired();

        builder.Property(r => r.UploadedAt)
            .HasColumnName("uploaded_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.HasIndex(r => new { r.TenantId, r.OccurredAt })
            .HasDatabaseName("ix_client_diag_tenant_occurred");

        builder.HasIndex(r => new { r.TenantId, r.CorrelationId })
            .HasDatabaseName("ix_client_diag_tenant_correlation")
            .HasFilter("correlation_id IS NOT NULL");

        builder.HasIndex(r => new { r.TenantId, r.OperationId })
            .HasDatabaseName("ix_client_diag_tenant_operation")
            .HasFilter("operation_id IS NOT NULL");

        builder.HasIndex(r => new { r.TenantId, r.DeviceId })
            .HasDatabaseName("ix_client_diag_tenant_device")
            .HasFilter("device_id IS NOT NULL");
    }
}
