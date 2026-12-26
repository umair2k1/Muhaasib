using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class CustomerPaymentAllocationConfiguration : IEntityTypeConfiguration<CustomerPaymentAllocation>
{
    public void Configure(EntityTypeBuilder<CustomerPaymentAllocation> builder)
    {
        builder.ToTable("customer_payment_allocations", t =>
        {
            t.HasCheckConstraint(
                "ck_custpayalloc_single_target",
                "(sale_id IS NOT NULL) <> (customer_udhaari_id IS NOT NULL)");
        });

        builder.HasKey(a => a.Id);

        builder.Property(a => a.Id)
            .HasColumnName("id");

        builder.Property(a => a.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(a => a.CustomerId)
            .HasColumnName("customer_id")
            .IsRequired();

        builder.Property(a => a.CustomerAccountPaymentId)
            .HasColumnName("customer_account_payment_id")
            .IsRequired();

        builder.Property(a => a.SaleId)
            .HasColumnName("sale_id");

        builder.Property(a => a.CustomerUdhaariId)
            .HasColumnName("customer_udhaari_id");

        builder.Property(a => a.SourceBranchId)
            .HasColumnName("source_branch_id")
            .IsRequired();

        builder.Property(a => a.TargetBranchId)
            .HasColumnName("target_branch_id")
            .IsRequired();

        builder.Property(a => a.AllocationBatchId)
            .HasColumnName("allocation_batch_id")
            .IsRequired();

        builder.Property(a => a.Amount)
            .HasColumnName("amount")
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(a => a.AllocationType)
            .HasColumnName("allocation_type")
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(a => a.AllocationDate)
            .HasColumnName("allocation_date")
            .IsRequired();

        builder.Property(a => a.AllocatedBy)
            .HasColumnName("allocated_by")
            .IsRequired();

        builder.Property(a => a.Notes)
            .HasColumnName("notes")
            .HasMaxLength(CustomerPaymentAllocation.MaxNotesLength);

        builder.Property(a => a.CreatedAt)
            .HasColumnName("created_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Property(a => a.DeviceId)
            .HasColumnName("device_id")
            .HasMaxLength(128);

        builder.Property(a => a.OperationId)
            .HasColumnName("operation_id")
            .HasMaxLength(128);

        builder.Property(a => a.IdempotencyKey)
            .HasColumnName("idempotency_key")
            .HasMaxLength(128);

        builder.HasIndex(a => new { a.TenantId, a.CustomerAccountPaymentId })
            .HasDatabaseName("ix_custpayalloc_payment");

        builder.HasIndex(a => new { a.TenantId, a.SaleId })
            .HasFilter("sale_id IS NOT NULL")
            .HasDatabaseName("ix_custpayalloc_sale");

        builder.HasIndex(a => new { a.TenantId, a.CustomerUdhaariId })
            .HasFilter("customer_udhaari_id IS NOT NULL")
            .HasDatabaseName("ix_custpayalloc_udhaari");

        builder.HasIndex(a => new { a.TenantId, a.CustomerId, a.CreatedAt })
            .HasDatabaseName("ix_custpayalloc_customer");

        builder.HasIndex(a => new { a.TenantId, a.AllocationBatchId })
            .HasDatabaseName("ix_custpayalloc_batch");

        builder.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(a => a.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<CustomerAccountPayment>()
            .WithMany()
            .HasForeignKey(a => a.CustomerAccountPaymentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Sale>()
            .WithMany()
            .HasForeignKey(a => a.SaleId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<CustomerUdhaari>()
            .WithMany()
            .HasForeignKey(a => a.CustomerUdhaariId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(a => a.SourceBranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(a => a.TargetBranchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
