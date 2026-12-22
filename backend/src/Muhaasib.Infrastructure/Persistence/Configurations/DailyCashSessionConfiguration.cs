using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class DailyCashSessionConfiguration : IEntityTypeConfiguration<DailyCashSession>
{
    public void Configure(EntityTypeBuilder<DailyCashSession> builder)
    {
        builder.ToTable("daily_cash_sessions", t =>
        {
            t.HasCheckConstraint(
                "ck_daily_cash_sessions_status",
                "status IN ('Open', 'PendingApproval', 'Closed')");
            t.HasCheckConstraint(
                "ck_daily_cash_sessions_opening_non_negative",
                "opening_cash >= 0");
            t.HasCheckConstraint(
                "ck_daily_cash_sessions_counted_non_negative",
                "counted_closing_cash IS NULL OR counted_closing_cash >= 0");
            t.HasCheckConstraint(
                "ck_daily_cash_sessions_reopen_count",
                "reopen_count >= 0");
            t.HasCheckConstraint(
                "ck_daily_cash_sessions_closed_at",
                "(status = 'Closed' AND closed_at IS NOT NULL) OR (status <> 'Closed' AND closed_at IS NULL)");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(x => x.BusinessDate).HasColumnName("business_date").IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
        builder.Property(x => x.OpeningCash).HasColumnName("opening_cash").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.OpeningNotes).HasColumnName("opening_notes").HasMaxLength(CashLimits.MaxNotesLength);
        builder.Property(x => x.OpenedByUserId).HasColumnName("opened_by_user_id").IsRequired();
        builder.Property(x => x.OpenedByDeviceId).HasColumnName("opened_by_device_id").HasMaxLength(CashLimits.MaxDeviceIdLength);
        builder.Property(x => x.OpenedAt).HasColumnName("opened_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.ExpectedClosingCash).HasColumnName("expected_closing_cash").HasPrecision(18, 2);
        builder.Property(x => x.CountedClosingCash).HasColumnName("counted_closing_cash").HasPrecision(18, 2);
        builder.Property(x => x.DiscrepancyAmount).HasColumnName("discrepancy_amount").HasPrecision(18, 2);
        builder.Property(x => x.DiscrepancyReason).HasColumnName("discrepancy_reason").HasMaxLength(CashLimits.MaxReasonLength);
        builder.Property(x => x.SubmittedByUserId).HasColumnName("submitted_by_user_id");
        builder.Property(x => x.SubmittedByDeviceId).HasColumnName("submitted_by_device_id").HasMaxLength(CashLimits.MaxDeviceIdLength);
        builder.Property(x => x.SubmittedAt).HasColumnName("submitted_at");
        builder.Property(x => x.ApprovedByUserId).HasColumnName("approved_by_user_id");
        builder.Property(x => x.ApprovedByDeviceId).HasColumnName("approved_by_device_id").HasMaxLength(CashLimits.MaxDeviceIdLength);
        builder.Property(x => x.ApprovedAt).HasColumnName("approved_at");
        builder.Property(x => x.ApprovalNotes).HasColumnName("approval_notes").HasMaxLength(CashLimits.MaxNotesLength);
        builder.Property(x => x.ClosedAt).HasColumnName("closed_at");
        builder.Property(x => x.ReopenCount).HasColumnName("reopen_count").HasDefaultValue(0).IsRequired();
        builder.Property(x => x.LastReopenedByUserId).HasColumnName("last_reopened_by_user_id");
        builder.Property(x => x.LastReopenedByDeviceId).HasColumnName("last_reopened_by_device_id").HasMaxLength(CashLimits.MaxDeviceIdLength);
        builder.Property(x => x.LastReopenedAt).HasColumnName("last_reopened_at");
        builder.Property(x => x.LastReopenReason).HasColumnName("last_reopen_reason").HasMaxLength(CashLimits.MaxReasonLength);
        builder.Property(x => x.RowVersion).HasColumnName("xmin").HasColumnType("xid").IsRowVersion();

        builder.HasIndex(x => new { x.TenantId, x.BranchId, x.BusinessDate })
            .IsUnique()
            .HasDatabaseName("ux_daily_cash_sessions_tenant_branch_date");
        builder.HasIndex(x => new { x.TenantId, x.Status, x.BusinessDate })
            .HasDatabaseName("ix_daily_cash_sessions_tenant_status_date");

        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.OpenedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.SubmittedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.ApprovedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.LastReopenedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
