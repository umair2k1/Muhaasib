using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class DailyCashSessionEventConfiguration : IEntityTypeConfiguration<DailyCashSessionEvent>
{
    public void Configure(EntityTypeBuilder<DailyCashSessionEvent> builder)
    {
        builder.ToTable("daily_cash_session_events", t =>
        {
            t.HasCheckConstraint(
                "ck_daily_cash_session_events_type",
                "event_type IN ('Opened', 'ClosingSubmitted', 'ClosingApproved', 'ClosingRejected', 'DayReopened')");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.SessionId).HasColumnName("session_id").IsRequired();
        builder.Property(x => x.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(x => x.BusinessDate).HasColumnName("business_date").IsRequired();
        builder.Property(x => x.EventType).HasColumnName("event_type").HasMaxLength(32).IsRequired();
        builder.Property(x => x.OpeningCash).HasColumnName("opening_cash").HasPrecision(18, 2);
        builder.Property(x => x.ExpectedClosingCash).HasColumnName("expected_closing_cash").HasPrecision(18, 2);
        builder.Property(x => x.CountedClosingCash).HasColumnName("counted_closing_cash").HasPrecision(18, 2);
        builder.Property(x => x.DiscrepancyAmount).HasColumnName("discrepancy_amount").HasPrecision(18, 2);
        builder.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(CashLimits.MaxReasonLength);
        builder.Property(x => x.ActorUserId).HasColumnName("actor_user_id").IsRequired();
        builder.Property(x => x.DeviceId).HasColumnName("device_id").HasMaxLength(CashLimits.MaxDeviceIdLength);
        builder.Property(x => x.OperationId).HasColumnName("operation_id").HasMaxLength(CashLimits.MaxOperationIdLength);
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.SessionId, x.Id })
            .HasDatabaseName("ix_daily_cash_session_events_session");

        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<DailyCashSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
