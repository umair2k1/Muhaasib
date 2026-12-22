using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class CustomerSavingsLedgerEntryConfiguration : IEntityTypeConfiguration<CustomerSavingsLedgerEntry>
{
    public void Configure(EntityTypeBuilder<CustomerSavingsLedgerEntry> builder)
    {
        builder.ToTable("customer_savings_ledger_entries", t =>
        {
            t.HasCheckConstraint(
                "ck_customer_savings_ledger_entry_type",
                "entry_type IN ('Deposit', 'Redemption', 'RedemptionReversal', 'Withdrawal', 'TransferOut', 'TransferIn', 'UdhaarSettlement', 'Bonus', 'OpeningBalance')");
            t.HasCheckConstraint(
                "ck_customer_savings_ledger_debit_credit",
                "debit >= 0 AND credit >= 0 AND ((debit > 0 AND credit = 0) OR (credit > 0 AND debit = 0))");
            t.HasCheckConstraint(
                "ck_customer_savings_ledger_direction",
                "(entry_type IN ('Deposit', 'RedemptionReversal', 'TransferIn', 'Bonus', 'OpeningBalance') AND credit > 0 AND debit = 0) OR " +
                "(entry_type IN ('Redemption', 'Withdrawal', 'TransferOut', 'UdhaarSettlement') AND debit > 0 AND credit = 0)");
            t.HasCheckConstraint(
                "ck_customer_savings_ledger_payment_mode",
                "payment_mode IS NULL OR payment_mode IN ('Cash', 'UPI', 'BankTransfer', 'DebitCard', 'CreditCard', 'Cheque')");
            t.HasCheckConstraint(
                "ck_customer_savings_ledger_mode_required",
                "(entry_type IN ('Deposit', 'Withdrawal') AND payment_mode IS NOT NULL) OR " +
                "(entry_type IN ('UdhaarSettlement', 'OpeningBalance') AND payment_mode IS NULL) OR " +
                "(entry_type NOT IN ('Deposit', 'Withdrawal', 'UdhaarSettlement', 'OpeningBalance'))");
            t.HasCheckConstraint(
                "ck_customer_savings_ledger_approval_required",
                "entry_type NOT IN ('Withdrawal', 'TransferOut', 'UdhaarSettlement') OR " +
                "(approved_by_user_id IS NOT NULL AND approved_at IS NOT NULL AND approved_by_device_id IS NOT NULL)");
            t.HasCheckConstraint(
                "ck_customer_savings_ledger_sale_link",
                "(entry_type IN ('Redemption', 'RedemptionReversal') AND sale_id IS NOT NULL) OR " +
                "(entry_type NOT IN ('Redemption', 'RedemptionReversal'))");
            t.HasCheckConstraint(
                "ck_customer_savings_ledger_reversal_link",
                "(entry_type = 'RedemptionReversal' AND reversed_entry_id IS NOT NULL) OR " +
                "(entry_type <> 'RedemptionReversal' AND reversed_entry_id IS NULL)");
            t.HasCheckConstraint(
                "ck_customer_savings_ledger_transfer_link",
                "(entry_type IN ('TransferOut', 'TransferIn') AND counterparty_customer_id IS NOT NULL AND counterparty_customer_id <> customer_id AND transfer_group_id IS NOT NULL) OR " +
                "(entry_type NOT IN ('TransferOut', 'TransferIn') AND counterparty_customer_id IS NULL AND transfer_group_id IS NULL)");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.SavingsAccountId).HasColumnName("savings_account_id").IsRequired();
        builder.Property(x => x.CustomerId).HasColumnName("customer_id").IsRequired();
        builder.Property(x => x.BranchId).HasColumnName("branch_id");
        builder.Property(x => x.EntryType).HasColumnName("entry_type").HasMaxLength(32).IsRequired();
        builder.Property(x => x.Debit).HasColumnName("debit").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.Credit).HasColumnName("credit").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.EntryDate).HasColumnName("entry_date").IsRequired();
        builder.Property(x => x.PaymentMode).HasColumnName("payment_mode").HasMaxLength(32);
        builder.Property(x => x.PaymentAccountId).HasColumnName("payment_account_id");
        builder.Property(x => x.Reference).HasColumnName("reference").HasMaxLength(SavingsLimits.MaxReferenceLength);
        builder.Property(x => x.Notes).HasColumnName("notes").HasMaxLength(SavingsLimits.MaxNotesLength);
        builder.Property(x => x.SaleId).HasColumnName("sale_id");
        builder.Property(x => x.CounterpartyCustomerId).HasColumnName("counterparty_customer_id");
        builder.Property(x => x.TransferGroupId).HasColumnName("transfer_group_id");
        builder.Property(x => x.ReversedEntryId).HasColumnName("reversed_entry_id");
        builder.Property(x => x.ApprovalRequestId).HasColumnName("approval_request_id");
        builder.Property(x => x.ApprovedByUserId).HasColumnName("approved_by_user_id");
        builder.Property(x => x.ApprovedByDeviceId).HasColumnName("approved_by_device_id").HasMaxLength(SavingsLimits.MaxDeviceIdLength);
        builder.Property(x => x.ApprovedAt).HasColumnName("approved_at");
        builder.Property(x => x.RecordedByUserId).HasColumnName("recorded_by_user_id").IsRequired();
        builder.Property(x => x.DeviceId).HasColumnName("device_id").HasMaxLength(SavingsLimits.MaxDeviceIdLength);
        builder.Property(x => x.OperationId).HasColumnName("operation_id").HasMaxLength(SavingsLimits.MaxOperationIdLength);
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.CustomerId, x.EntryDate })
            .HasDatabaseName("ix_customer_savings_ledger_tenant_customer_date");
        builder.HasIndex(x => new { x.TenantId, x.SavingsAccountId, x.EntryDate })
            .HasDatabaseName("ix_customer_savings_ledger_tenant_account_date");
        builder.HasIndex(x => new { x.TenantId, x.SaleId })
            .HasFilter("sale_id IS NOT NULL")
            .HasDatabaseName("ix_customer_savings_ledger_tenant_sale");
        builder.HasIndex(x => x.ReversedEntryId)
            .IsUnique()
            .HasFilter("reversed_entry_id IS NOT NULL")
            .HasDatabaseName("ux_customer_savings_ledger_reversed_entry_id");
        builder.HasIndex(x => new { x.TenantId, x.ApprovalRequestId })
            .IsUnique()
            .HasFilter("approval_request_id IS NOT NULL")
            .HasDatabaseName("ux_customer_savings_ledger_approval_request_id");
        builder.HasIndex(x => new { x.TenantId, x.TransferGroupId, x.EntryType })
            .IsUnique()
            .HasFilter("transfer_group_id IS NOT NULL")
            .HasDatabaseName("ux_customer_savings_ledger_transfer_group_type");

        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CustomerSavingsAccount>().WithMany().HasForeignKey(x => x.SavingsAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Sale>().WithMany().HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Customer>().WithMany().HasForeignKey(x => x.CounterpartyCustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CustomerSavingsLedgerEntry>().WithMany().HasForeignKey(x => x.ReversedEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApprovalRequest>().WithMany().HasForeignKey(x => x.ApprovalRequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.ApprovedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.RecordedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
