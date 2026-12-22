using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class CustomerAccountPaymentConfiguration : IEntityTypeConfiguration<CustomerAccountPayment>
{
    public void Configure(EntityTypeBuilder<CustomerAccountPayment> builder)
    {
        builder.ToTable("customer_account_payments");

        builder.HasKey(p => p.Id);

        builder.Property(p => p.Id)
            .HasColumnName("id");

        builder.Property(p => p.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(p => p.CustomerId)
            .HasColumnName("customer_id")
            .IsRequired();

        builder.Property(p => p.BranchId)
            .HasColumnName("branch_id")
            .IsRequired();

        builder.Property(p => p.Amount)
            .HasColumnName("amount")
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(p => p.PaymentMode)
            .HasColumnName("payment_mode")
            .IsRequired();

        builder.Property(p => p.PaymentAccountId)
            .HasColumnName("payment_account_id");

        builder.Property(p => p.PaymentDate)
            .HasColumnName("payment_date")
            .IsRequired();

        builder.Property(p => p.Reference)
            .HasColumnName("reference")
            .HasMaxLength(CustomerAccountPayment.MaxReferenceLength);

        builder.Property(p => p.Notes)
            .HasColumnName("notes")
            .HasMaxLength(CustomerAccountPayment.MaxNotesLength);

        builder.Property(p => p.ReceivedBy)
            .HasColumnName("received_by")
            .IsRequired();

        builder.Property(p => p.CreatedAt)
            .HasColumnName("created_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Property(p => p.DeviceId)
            .HasColumnName("device_id")
            .HasMaxLength(128);

        builder.Property(p => p.OperationId)
            .HasColumnName("operation_id")
            .HasMaxLength(128);

        builder.Property(p => p.IdempotencyKey)
            .HasColumnName("idempotency_key")
            .HasMaxLength(128);

        builder.HasIndex(p => new { p.TenantId, p.CustomerId, p.PaymentDate, p.CreatedAt })
            .HasDatabaseName("ix_custacctpay_customer");

        builder.HasIndex(p => new { p.TenantId, p.BranchId, p.PaymentDate })
            .HasDatabaseName("ix_custacctpay_branch");

        builder.HasIndex(p => new { p.TenantId, p.CustomerId, p.ReceivedBy, p.IdempotencyKey })
            .HasDatabaseName("ix_custacctpay_customer_idem")
            .IsUnique()
            .HasFilter("idempotency_key IS NOT NULL");

        builder.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(p => p.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(p => p.BranchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
