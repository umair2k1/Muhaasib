using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class EmployeeAdvanceLedgerEntryConfiguration : IEntityTypeConfiguration<EmployeeAdvanceLedgerEntry>
{
    public void Configure(EntityTypeBuilder<EmployeeAdvanceLedgerEntry> builder)
    {
        builder.ToTable("employee_advance_ledger_entries", t =>
        {
            t.HasCheckConstraint(
                "ck_employee_advance_ledger_entry_type",
                "entry_type IN ('Disbursement', 'Repayment', 'SalaryDeduction', 'DisbursementReversal', 'RepaymentReversal')");
            t.HasCheckConstraint(
                "ck_employee_advance_ledger_debit_credit_non_negative",
                "debit >= 0 AND credit >= 0 AND ((debit > 0 AND credit = 0) OR (credit > 0 AND debit = 0))");
            t.HasCheckConstraint(
                "ck_employee_advance_ledger_payment_mode",
                "payment_mode IS NULL OR payment_mode IN ('Cash', 'UPI', 'BankTransfer', 'Cheque')");
            t.HasCheckConstraint(
                "ck_employee_advance_ledger_reversal_link",
                "(entry_type IN ('DisbursementReversal', 'RepaymentReversal') AND reversed_entry_id IS NOT NULL) OR (entry_type NOT IN ('DisbursementReversal', 'RepaymentReversal') AND reversed_entry_id IS NULL)");
            t.HasCheckConstraint(
                "ck_employee_advance_ledger_expense_link",
                "linked_expense_id IS NULL OR entry_type = 'SalaryDeduction'");
            t.HasCheckConstraint(
                "ck_employee_advance_ledger_direction",
                "(entry_type IN ('Disbursement', 'RepaymentReversal') AND debit > 0 AND credit = 0) OR (entry_type IN ('Repayment', 'SalaryDeduction', 'DisbursementReversal') AND credit > 0 AND debit = 0)");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.AdvanceId).HasColumnName("advance_id").IsRequired();
        builder.Property(x => x.EmployeeUserId).HasColumnName("employee_user_id").IsRequired();
        builder.Property(x => x.BranchId).HasColumnName("branch_id");
        builder.Property(x => x.EntryType).HasColumnName("entry_type").HasMaxLength(32).IsRequired();
        builder.Property(x => x.Debit).HasColumnName("debit").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.Credit).HasColumnName("credit").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.EntryDate).HasColumnName("entry_date").IsRequired();
        builder.Property(x => x.PaymentMode).HasColumnName("payment_mode").HasMaxLength(32);
        builder.Property(x => x.PaymentAccountId).HasColumnName("payment_account_id");
        builder.Property(x => x.LinkedExpenseId).HasColumnName("linked_expense_id");
        builder.Property(x => x.ReversedEntryId).HasColumnName("reversed_entry_id");
        builder.Property(x => x.Reference).HasColumnName("reference").HasMaxLength(EmployeeAdvanceLimits.MaxReferenceLength);
        builder.Property(x => x.Notes).HasColumnName("notes").HasMaxLength(EmployeeAdvanceLimits.MaxNotesLength);
        builder.Property(x => x.RecordedByUserId).HasColumnName("recorded_by_user_id").IsRequired();
        builder.Property(x => x.DeviceId).HasColumnName("device_id").HasMaxLength(EmployeeAdvanceLimits.MaxDeviceIdLength);
        builder.Property(x => x.OperationId).HasColumnName("operation_id").HasMaxLength(EmployeeAdvanceLimits.MaxOperationIdLength);
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.AdvanceId, x.EntryDate })
            .HasDatabaseName("ix_employee_advance_ledger_tenant_advance_date");
        builder.HasIndex(x => new { x.TenantId, x.EmployeeUserId, x.EntryDate })
            .HasDatabaseName("ix_employee_advance_ledger_tenant_employee_date");
        builder.HasIndex(x => x.ReversedEntryId)
            .IsUnique()
            .HasFilter("reversed_entry_id IS NOT NULL")
            .HasDatabaseName("ux_employee_advance_ledger_reversed_entry_id");
        builder.HasIndex(x => x.AdvanceId)
            .IsUnique()
            .HasFilter("entry_type = 'Disbursement'")
            .HasDatabaseName("ux_employee_advance_ledger_disbursement_per_advance");

        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeAdvance>().WithMany().HasForeignKey(x => x.AdvanceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.EmployeeUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Expense>().WithMany().HasForeignKey(x => x.LinkedExpenseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<EmployeeAdvanceLedgerEntry>().WithMany().HasForeignKey(x => x.ReversedEntryId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.RecordedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
