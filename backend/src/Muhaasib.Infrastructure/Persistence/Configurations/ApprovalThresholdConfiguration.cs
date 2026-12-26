using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class ApprovalThresholdConfiguration : IEntityTypeConfiguration<ApprovalThreshold>
{
    public void Configure(EntityTypeBuilder<ApprovalThreshold> builder)
    {
        builder.ToTable("approval_thresholds", t =>
        {
            t.HasCheckConstraint(
                "ck_approval_thresholds_operation_type",
                "operation_type IN ('ExpenseThreshold', 'SupplierPaymentThreshold', 'ManualUdhaariThreshold')");
            t.HasCheckConstraint(
                "ck_approval_thresholds_amount",
                "threshold_amount >= 0");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");

        builder.Property(x => x.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(x => x.OperationType)
            .HasColumnName("operation_type")
            .HasMaxLength(80)
            .IsRequired();

        builder.Property(x => x.WorkerUserId)
            .HasColumnName("worker_user_id");

        builder.Property(x => x.ThresholdAmount)
            .HasColumnName("threshold_amount")
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(x => x.UpdatedByUserId)
            .HasColumnName("updated_by_user_id")
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Property(x => x.RowVersion)
            .HasColumnName("xmin")
            .IsRowVersion();

        builder.HasIndex(x => new { x.TenantId, x.OperationType })
            .HasDatabaseName("ix_approval_thresholds_tenant_op");

        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(x => x.TenantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.WorkerUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UpdatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
