using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class WasooliDepositConfiguration : IEntityTypeConfiguration<WasooliDeposit>
{
    public void Configure(EntityTypeBuilder<WasooliDeposit> builder)
    {
        builder.ToTable("wasooli_deposits", t =>
        {
            t.HasCheckConstraint(
                "ck_wasooli_deposits_source",
                "source IN ('WorkerSubmitted', 'OwnerDirectEntry')");
            t.HasCheckConstraint(
                "ck_wasooli_deposits_status",
                "status IN ('PendingVerification', 'Verified', 'Rejected')");
            t.HasCheckConstraint(
                "ck_wasooli_deposits_declared_amount",
                "declared_deposit_amount > 0");
            t.HasCheckConstraint(
                "ck_wasooli_deposits_verified_amount",
                "(status = 'PendingVerification' AND verified_amount IS NULL AND discrepancy_amount IS NULL) OR " +
                "(status = 'Verified' AND verified_amount > 0 AND verified_amount <= declared_deposit_amount AND discrepancy_amount = declared_deposit_amount - verified_amount) OR " +
                "(status = 'Rejected' AND verified_amount = 0 AND discrepancy_amount = declared_deposit_amount)");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.WorkerUserId).HasColumnName("worker_user_id").IsRequired();
        builder.Property(x => x.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(x => x.DeclaredDepositAmount).HasColumnName("declared_deposit_amount").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.VerifiedAmount).HasColumnName("verified_amount").HasPrecision(18, 2);
        builder.Property(x => x.DiscrepancyAmount).HasColumnName("discrepancy_amount").HasPrecision(18, 2);
        builder.Property(x => x.Source).HasColumnName("source").HasMaxLength(32).IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        builder.Property(x => x.DepositDate).HasColumnName("deposit_date").IsRequired();
        builder.Property(x => x.SubmittedByUserId).HasColumnName("submitted_by_user_id").IsRequired();
        builder.Property(x => x.SubmittedAt).HasColumnName("submitted_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.VerifiedByUserId).HasColumnName("verified_by_user_id");
        builder.Property(x => x.VerifiedAt).HasColumnName("verified_at");
        builder.Property(x => x.Notes).HasColumnName("notes").HasMaxLength(WasooliDeposit.MaxNotesLength);
        builder.Property(x => x.VerificationNotes).HasColumnName("verification_notes").HasMaxLength(WasooliDeposit.MaxNotesLength);
        builder.Property(x => x.DeviceId).HasColumnName("device_id").HasMaxLength(128);
        builder.Property(x => x.OperationId).HasColumnName("operation_id").HasMaxLength(128);
        builder.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(128);
        builder.Property(x => x.RowVersion).HasColumnName("xmin").IsRowVersion();

        builder.HasIndex(x => new { x.TenantId, x.WorkerUserId, x.Status })
            .HasDatabaseName("ix_wasooli_deposits_tenant_worker_status");
        builder.HasIndex(x => new { x.TenantId, x.BranchId, x.DepositDate })
            .HasDatabaseName("ix_wasooli_deposits_tenant_branch_date");

        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.WorkerUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.SubmittedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.VerifiedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
