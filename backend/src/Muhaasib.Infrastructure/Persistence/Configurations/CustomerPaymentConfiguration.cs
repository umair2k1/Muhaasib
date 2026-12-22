using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class CustomerPaymentConfiguration : IEntityTypeConfiguration<CustomerPayment>
{
    public void Configure(EntityTypeBuilder<CustomerPayment> builder)
    {
        builder.ToTable("customer_payments");

        builder.HasKey(p => p.Id);

        builder.Property(p => p.Id)
            .HasColumnName("id");

        builder.Property(p => p.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(p => p.SaleId)
            .HasColumnName("sale_id")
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

        builder.HasIndex(p => new { p.TenantId, p.SaleId })
            .HasDatabaseName("ix_custpay_sale");

        builder.HasIndex(p => new { p.TenantId, p.SaleId, p.ReceivedBy, p.IdempotencyKey })
            .HasDatabaseName("ix_custpay_sale_idem");

        builder.HasOne<Sale>()
            .WithMany()
            .HasForeignKey(p => p.SaleId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
