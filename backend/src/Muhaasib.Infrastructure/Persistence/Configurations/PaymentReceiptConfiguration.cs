using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class PaymentReceiptConfiguration : IEntityTypeConfiguration<PaymentReceipt>
{
    public void Configure(EntityTypeBuilder<PaymentReceipt> builder)
    {
        builder.ToTable("payment_receipts", t =>
        {
            t.HasCheckConstraint("ck_payment_receipts_source",
                "(customer_payment_id IS NOT NULL AND customer_account_payment_id IS NULL) OR " +
                "(customer_payment_id IS NULL AND customer_account_payment_id IS NOT NULL)");
            t.HasCheckConstraint("ck_payment_receipts_amount", "amount > 0");
        });

        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasColumnName("id");
        builder.Property(r => r.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(r => r.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(r => r.ReceiptNumber).HasColumnName("receipt_number").HasMaxLength(32).IsRequired();
        builder.Property(r => r.ReceiptDate).HasColumnName("receipt_date").IsRequired();
        builder.Property(r => r.CustomerPaymentId).HasColumnName("customer_payment_id");
        builder.Property(r => r.CustomerAccountPaymentId).HasColumnName("customer_account_payment_id");
        builder.Property(r => r.SaleId).HasColumnName("sale_id");
        builder.Property(r => r.InvoiceNumber).HasColumnName("invoice_number").HasMaxLength(32);
        builder.Property(r => r.CustomerId).HasColumnName("customer_id");
        builder.Property(r => r.CustomerName).HasColumnName("customer_name").HasMaxLength(200).IsRequired();
        builder.Property(r => r.PaymentMode).HasColumnName("payment_mode").HasMaxLength(32).IsRequired();
        builder.Property(r => r.Amount).HasColumnName("amount").HasPrecision(18, 2).IsRequired();
        builder.Property(r => r.Notes).HasColumnName("notes").HasMaxLength(500);
        builder.Property(r => r.CreatedBy).HasColumnName("created_by").IsRequired();
        builder.Property(r => r.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(r => r.DeviceId).HasColumnName("device_id").HasMaxLength(128);
        builder.Property(r => r.OperationId).HasColumnName("operation_id").HasMaxLength(128);

        builder.HasIndex(r => new { r.TenantId, r.ReceiptNumber })
            .IsUnique()
            .HasDatabaseName("uq_payment_receipts_tenant_number");
        builder.HasIndex(r => new { r.TenantId, r.CustomerPaymentId })
            .IsUnique()
            .HasFilter("customer_payment_id IS NOT NULL")
            .HasDatabaseName("uq_payment_receipts_customer_payment");
        builder.HasIndex(r => new { r.TenantId, r.CustomerAccountPaymentId })
            .IsUnique()
            .HasFilter("customer_account_payment_id IS NOT NULL")
            .HasDatabaseName("uq_payment_receipts_account_payment");
        builder.HasIndex(r => new { r.TenantId, r.BranchId, r.ReceiptDate })
            .HasDatabaseName("ix_payment_receipts_tenant_branch_date");

        builder.HasOne<Branch>().WithMany().HasForeignKey(r => r.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CustomerPayment>().WithMany().HasForeignKey(r => r.CustomerPaymentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CustomerAccountPayment>().WithMany().HasForeignKey(r => r.CustomerAccountPaymentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Sale>().WithMany().HasForeignKey(r => r.SaleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Customer>().WithMany().HasForeignKey(r => r.CustomerId).OnDelete(DeleteBehavior.Restrict);
    }
}
