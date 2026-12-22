using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.OpeningBalances;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class OpeningBalanceJournalEntryConfiguration : IEntityTypeConfiguration<OpeningBalanceJournalEntry>
{
    public void Configure(EntityTypeBuilder<OpeningBalanceJournalEntry> builder)
    {
        builder.ToTable("opening_balance_journal_entries", t =>
        {
            t.HasCheckConstraint(
                "ck_opening_balance_journal_category",
                "category IN ('Customers', 'Suppliers', 'Savings', 'Inventory', 'ShopCash', 'WorkerCash', 'Bank', 'Upi', 'CardClearing', 'PendingVerificationClearing')");
            t.HasCheckConstraint(
                "ck_opening_balance_journal_side",
                "account_side IN ('Asset', 'Liability', 'Equity')");
            t.HasCheckConstraint(
                "ck_opening_balance_journal_debit_credit",
                "debit >= 0 AND credit >= 0 AND ((debit > 0 AND credit = 0) OR (credit > 0 AND debit = 0))");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.SessionId).HasColumnName("session_id").IsRequired();
        builder.Property(x => x.BatchId).HasColumnName("batch_id").IsRequired();
        builder.Property(x => x.Category).HasColumnName("category").HasMaxLength(40).IsRequired();
        builder.Property(x => x.AccountCode).HasColumnName("account_code").HasMaxLength(OpeningBalanceLimits.MaxAccountCodeLength).IsRequired();
        builder.Property(x => x.AccountName).HasColumnName("account_name").HasMaxLength(OpeningBalanceLimits.MaxAccountNameLength).IsRequired();
        builder.Property(x => x.AccountSide).HasColumnName("account_side").HasMaxLength(16).IsRequired();
        builder.Property(x => x.Debit).HasColumnName("debit").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.Credit).HasColumnName("credit").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.EntryDate).HasColumnName("entry_date").IsRequired();
        builder.Property(x => x.SubLedgerType).HasColumnName("sub_ledger_type").HasMaxLength(64).IsRequired();
        builder.Property(x => x.SubLedgerRefId).HasColumnName("sub_ledger_ref_id").HasMaxLength(OpeningBalanceLimits.MaxRefLength).IsRequired();
        builder.Property(x => x.EntityId).HasColumnName("entity_id");
        builder.Property(x => x.BranchId).HasColumnName("branch_id");
        builder.Property(x => x.Notes).HasColumnName("notes").HasMaxLength(OpeningBalanceLimits.MaxNotesLength);
        builder.Property(x => x.RecordedByUserId).HasColumnName("recorded_by_user_id").IsRequired();
        builder.Property(x => x.DeviceId).HasColumnName("device_id").HasMaxLength(OpeningBalanceLimits.MaxDeviceIdLength);
        builder.Property(x => x.OperationId).HasColumnName("operation_id").HasMaxLength(OpeningBalanceLimits.MaxOperationIdLength);
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.SessionId, x.Category, x.Id })
            .HasDatabaseName("ix_opening_balance_journal_tenant_session_cat");
        builder.HasIndex(x => new { x.TenantId, x.BatchId })
            .HasDatabaseName("ix_opening_balance_journal_tenant_batch");

        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<OpeningBalanceMigrationSession>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<OpeningBalanceBatch>().WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.RecordedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
