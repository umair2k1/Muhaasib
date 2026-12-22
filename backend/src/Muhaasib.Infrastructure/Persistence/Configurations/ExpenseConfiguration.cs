using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class ExpenseConfiguration : IEntityTypeConfiguration<Expense>
{
    public void Configure(EntityTypeBuilder<Expense> builder)
    {
        builder.ToTable("expenses", t =>
        {
            t.HasCheckConstraint("CK_expenses_amount", "amount > 0");
            t.HasCheckConstraint("ck_expenses_payment_mode", "payment_mode IN ('Cash', 'UPI', 'BankTransfer', 'Cheque')");
        });

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Id)
            .HasColumnName("id");

        builder.Property(e => e.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(e => e.BranchId)
            .HasColumnName("branch_id");

        builder.Property(e => e.Description)
            .HasColumnName("description")
            .IsRequired();

        builder.Property(e => e.Amount)
            .HasColumnName("amount")
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(e => e.Category)
            .HasColumnName("category")
            .IsRequired();

        builder.Property(e => e.CategoryId)
            .HasColumnName("category_id");

        builder.Property(e => e.PaymentMode)
            .HasColumnName("payment_mode")
            .HasMaxLength(32)
            .HasDefaultValue(ExpensePaymentMode.Cash)
            .IsRequired();

        builder.Property(e => e.PaymentAccountId)
            .HasColumnName("payment_account_id");

        builder.Property(e => e.ExpenseDate)
            .HasColumnName("expense_date")
            .IsRequired();

        builder.Property(e => e.Notes)
            .HasColumnName("notes");

        builder.Property(e => e.CreatedBy)
            .HasColumnName("created_by")
            .IsRequired();

        builder.Property(e => e.CreatedAt)
            .HasColumnName("created_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Property(e => e.DeviceId)
            .HasColumnName("device_id")
            .HasMaxLength(128);

        builder.Property(e => e.OperationId)
            .HasColumnName("operation_id")
            .HasMaxLength(128);

        builder.Property(e => e.ApprovalRequestId)
            .HasColumnName("approval_request_id");

        builder.HasIndex(e => new { e.TenantId, e.BranchId, e.ExpenseDate })
            .HasDatabaseName("ix_expenses_tenant_branch_date");

        builder.HasIndex(e => e.ApprovalRequestId)
            .IsUnique()
            .HasFilter("approval_request_id IS NOT NULL")
            .HasDatabaseName("ux_expenses_approval_request_id");

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(e => e.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ExpenseCategory>()
            .WithMany()
            .HasForeignKey(e => e.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApprovalRequest>()
            .WithMany()
            .HasForeignKey(e => e.ApprovalRequestId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
