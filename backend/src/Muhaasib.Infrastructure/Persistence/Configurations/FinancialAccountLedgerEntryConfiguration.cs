using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class FinancialAccountLedgerEntryConfiguration : IEntityTypeConfiguration<FinancialAccountLedgerEntry>
{
    public void Configure(EntityTypeBuilder<FinancialAccountLedgerEntry> builder)
    {
        builder.ToTable("financial_account_ledger_entries", t =>
        {
            t.HasCheckConstraint(
                "ck_financial_account_ledger_entry_type",
                "entry_type IN ('OpeningBalance', 'TransferOut', 'TransferIn', 'TransferReversalOut', 'TransferReversalIn', 'PaymentIn', 'PaymentOut', 'AdjustmentDebit', 'AdjustmentCredit')");
            t.HasCheckConstraint(
                "ck_financial_account_ledger_debit_credit",
                "debit >= 0 AND credit >= 0 AND ((debit > 0 AND credit = 0) OR (credit > 0 AND debit = 0))");
            t.HasCheckConstraint(
                "ck_financial_account_ledger_direction",
                "(entry_type IN ('OpeningBalance', 'TransferIn', 'TransferReversalIn', 'PaymentIn', 'AdjustmentDebit') AND debit > 0 AND credit = 0) OR " +
                "(entry_type IN ('TransferOut', 'TransferReversalOut', 'PaymentOut', 'AdjustmentCredit') AND credit > 0 AND debit = 0)");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.AccountId).HasColumnName("account_id").IsRequired();
        builder.Property(x => x.BranchId).HasColumnName("branch_id");
        builder.Property(x => x.EntryType).HasColumnName("entry_type").HasMaxLength(32).IsRequired();
        builder.Property(x => x.Debit).HasColumnName("debit").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.Credit).HasColumnName("credit").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.EntryDate).HasColumnName("entry_date").IsRequired();
        builder.Property(x => x.TransferId).HasColumnName("transfer_id");
        builder.Property(x => x.RefType).HasColumnName("ref_type").HasMaxLength(64).IsRequired();
        builder.Property(x => x.RefId).HasColumnName("ref_id").HasMaxLength(128).IsRequired();
        builder.Property(x => x.Notes).HasColumnName("notes").HasMaxLength(CashLimits.MaxNotesLength);
        builder.Property(x => x.RecordedByUserId).HasColumnName("recorded_by_user_id").IsRequired();
        builder.Property(x => x.DeviceId).HasColumnName("device_id").HasMaxLength(CashLimits.MaxDeviceIdLength);
        builder.Property(x => x.OperationId).HasColumnName("operation_id").HasMaxLength(CashLimits.MaxOperationIdLength);
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.AccountId, x.EntryDate, x.Id })
            .HasDatabaseName("ix_financial_account_ledger_account_date");
        builder.HasIndex(x => new { x.TenantId, x.TransferId })
            .HasFilter("transfer_id IS NOT NULL")
            .HasDatabaseName("ix_financial_account_ledger_transfer");

        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialAccount>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<InternalTransfer>().WithMany().HasForeignKey(x => x.TransferId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.RecordedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
