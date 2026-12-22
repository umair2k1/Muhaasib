using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class SupplierTransactionConfiguration : IEntityTypeConfiguration<SupplierTransaction>
{
    public void Configure(EntityTypeBuilder<SupplierTransaction> builder)
    {
        builder.ToTable("supplier_transactions", t =>
        {
            t.HasCheckConstraint("CK_supplier_transactions_type",
                "type IN ('Bill', 'Payment', 'OpeningBalance')");
            t.HasCheckConstraint("CK_supplier_transactions_amount",
                "amount > 0");
            t.HasCheckConstraint("CK_supplier_transactions_payment_mode",
                "payment_mode IS NULL OR payment_mode IN ('Cash', 'UPI', 'BankTransfer', 'Cheque', 'Credit')");
        });

        builder.HasKey(t => t.Id);

        builder.Property(t => t.Id)
            .HasColumnName("id");

        builder.Property(t => t.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(t => t.SupplierId)
            .HasColumnName("supplier_id")
            .IsRequired();

        builder.Property(t => t.BranchId)
            .HasColumnName("branch_id");

        builder.Property(t => t.Type)
            .HasColumnName("type")
            .IsRequired();

        builder.Property(t => t.Amount)
            .HasColumnName("amount")
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(t => t.PaymentMode)
            .HasColumnName("payment_mode");

        builder.Property(t => t.PaymentAccountId)
            .HasColumnName("payment_account_id");

        builder.Property(t => t.ReferenceNo)
            .HasColumnName("reference_no");

        builder.Property(t => t.TxnDate)
            .HasColumnName("txn_date")
            .IsRequired();

        builder.Property(t => t.Notes)
            .HasColumnName("notes");

        builder.Property(t => t.CreatedBy)
            .HasColumnName("created_by")
            .IsRequired();

        builder.Property(t => t.CreatedAt)
            .HasColumnName("created_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Property(t => t.DeviceId)
            .HasColumnName("device_id")
            .HasMaxLength(128);

        builder.Property(t => t.OperationId)
            .HasColumnName("operation_id")
            .HasMaxLength(128);

        builder.Property(t => t.ApprovalRequestId)
            .HasColumnName("approval_request_id");

        builder.HasIndex(t => new { t.TenantId, t.SupplierId })
            .HasDatabaseName("ix_suppliertxn_supplier");

        builder.HasIndex(t => t.ApprovalRequestId)
            .IsUnique()
            .HasFilter("approval_request_id IS NOT NULL")
            .HasDatabaseName("ux_supplier_transactions_approval_request_id");

        builder.HasOne<Supplier>()
            .WithMany()
            .HasForeignKey(t => t.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(t => t.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApprovalRequest>()
            .WithMany()
            .HasForeignKey(t => t.ApprovalRequestId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
