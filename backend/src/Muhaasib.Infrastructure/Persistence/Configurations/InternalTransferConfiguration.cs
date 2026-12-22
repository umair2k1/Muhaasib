using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class InternalTransferConfiguration : IEntityTypeConfiguration<InternalTransfer>
{
    public void Configure(EntityTypeBuilder<InternalTransfer> builder)
    {
        builder.ToTable("internal_transfers", t =>
        {
            t.HasCheckConstraint("ck_internal_transfers_amount_positive", "amount > 0");
            t.HasCheckConstraint("ck_internal_transfers_distinct_accounts", "from_account_id <> to_account_id");
            t.HasCheckConstraint(
                "ck_internal_transfers_reversal_reason",
                "(reversal_of_transfer_id IS NULL) OR (reversal_reason IS NOT NULL AND length(btrim(reversal_reason)) > 0)");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.TransferNumber).HasColumnName("transfer_number").HasMaxLength(CashLimits.MaxTransferNumberLength).IsRequired();
        builder.Property(x => x.FromAccountId).HasColumnName("from_account_id").IsRequired();
        builder.Property(x => x.ToAccountId).HasColumnName("to_account_id").IsRequired();
        builder.Property(x => x.FromBranchId).HasColumnName("from_branch_id");
        builder.Property(x => x.ToBranchId).HasColumnName("to_branch_id");
        builder.Property(x => x.Amount).HasColumnName("amount").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.TransferDate).HasColumnName("transfer_date").IsRequired();
        builder.Property(x => x.Reference).HasColumnName("reference").HasMaxLength(CashLimits.MaxReferenceLength);
        builder.Property(x => x.Notes).HasColumnName("notes").HasMaxLength(CashLimits.MaxNotesLength);
        builder.Property(x => x.ReversalOfTransferId).HasColumnName("reversal_of_transfer_id");
        builder.Property(x => x.ReversalReason).HasColumnName("reversal_reason").HasMaxLength(CashLimits.MaxReasonLength);
        builder.Property(x => x.RecordedByUserId).HasColumnName("recorded_by_user_id").IsRequired();
        builder.Property(x => x.DeviceId).HasColumnName("device_id").HasMaxLength(CashLimits.MaxDeviceIdLength);
        builder.Property(x => x.OperationId).HasColumnName("operation_id").HasMaxLength(CashLimits.MaxOperationIdLength);
        builder.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(CashLimits.MaxOperationIdLength);
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.TransferNumber })
            .IsUnique()
            .HasDatabaseName("ux_internal_transfers_tenant_number");
        builder.HasIndex(x => x.ReversalOfTransferId)
            .IsUnique()
            .HasFilter("reversal_of_transfer_id IS NOT NULL")
            .HasDatabaseName("ux_internal_transfers_reversal_of_id");
        builder.HasIndex(x => new { x.TenantId, x.TransferDate })
            .HasDatabaseName("ix_internal_transfers_tenant_date");
        builder.HasIndex(x => new { x.TenantId, x.FromAccountId, x.TransferDate })
            .HasDatabaseName("ix_internal_transfers_from_account");
        builder.HasIndex(x => new { x.TenantId, x.ToAccountId, x.TransferDate })
            .HasDatabaseName("ix_internal_transfers_to_account");

        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialAccount>().WithMany().HasForeignKey(x => x.FromAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialAccount>().WithMany().HasForeignKey(x => x.ToAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.FromBranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.ToBranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<InternalTransfer>().WithMany().HasForeignKey(x => x.ReversalOfTransferId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.RecordedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
