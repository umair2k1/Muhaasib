using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class WorkerCashLedgerEntryConfiguration : IEntityTypeConfiguration<WorkerCashLedgerEntry>
{
    public void Configure(EntityTypeBuilder<WorkerCashLedgerEntry> builder)
    {
        builder.ToTable("wasooli_worker_cash_ledger_entries", t =>
        {
            t.HasCheckConstraint(
                "ck_worker_cash_ledger_entry_type",
                "entry_type IN ('CollectionDeclared', 'OwnerDirectEntryIn', 'DepositVerified', 'OwnerDirectDepositOut', 'OpeningBalance')");
            t.HasCheckConstraint(
                "ck_worker_cash_ledger_one_side",
                "(debit > 0 AND credit = 0) OR (credit > 0 AND debit = 0)");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").UseIdentityByDefaultColumn();
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.WorkerUserId).HasColumnName("worker_user_id").IsRequired();
        builder.Property(x => x.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(x => x.EntryType).HasColumnName("entry_type").HasMaxLength(40).IsRequired();
        builder.Property(x => x.Debit).HasColumnName("debit").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.Credit).HasColumnName("credit").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.EntryDate).HasColumnName("entry_date").IsRequired();
        builder.Property(x => x.CollectionId).HasColumnName("collection_id");
        builder.Property(x => x.DepositId).HasColumnName("deposit_id");
        builder.Property(x => x.RefId).HasColumnName("ref_id").HasMaxLength(128).IsRequired();
        builder.Property(x => x.RecordedByUserId).HasColumnName("recorded_by_user_id").IsRequired();
        builder.Property(x => x.DeviceId).HasColumnName("device_id").HasMaxLength(128);
        builder.Property(x => x.OperationId).HasColumnName("operation_id").HasMaxLength(128);
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.WorkerUserId, x.EntryDate, x.Id })
            .HasDatabaseName("ix_worker_cash_ledger_tenant_worker_date");
        builder.HasIndex(x => new { x.TenantId, x.BranchId, x.EntryDate })
            .HasDatabaseName("ix_worker_cash_ledger_tenant_branch_date");

        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.WorkerUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WasooliCollection>().WithMany().HasForeignKey(x => x.CollectionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<WasooliDeposit>().WithMany().HasForeignKey(x => x.DepositId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.RecordedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
