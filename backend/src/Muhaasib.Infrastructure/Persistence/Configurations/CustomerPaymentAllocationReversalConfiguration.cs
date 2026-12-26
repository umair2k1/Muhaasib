using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class CustomerPaymentAllocationReversalConfiguration : IEntityTypeConfiguration<CustomerPaymentAllocationReversal>
{
    public void Configure(EntityTypeBuilder<CustomerPaymentAllocationReversal> builder)
    {
        builder.ToTable("customer_payment_allocation_reversals", t =>
        {
            t.HasCheckConstraint(
                "ck_custpayallocrev_single_target",
                "(sale_id IS NOT NULL) <> (customer_udhaari_id IS NOT NULL)");
        });

        builder.HasKey(r => r.Id);

        builder.Property(r => r.Id).HasColumnName("id");
        builder.Property(r => r.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(r => r.CustomerId).HasColumnName("customer_id").IsRequired();
        builder.Property(r => r.CustomerPaymentAllocationId).HasColumnName("customer_payment_allocation_id").IsRequired();
        builder.Property(r => r.CustomerAccountPaymentId).HasColumnName("customer_account_payment_id").IsRequired();
        builder.Property(r => r.SaleId).HasColumnName("sale_id");
        builder.Property(r => r.CustomerUdhaariId).HasColumnName("customer_udhaari_id");
        builder.Property(r => r.SourceBranchId).HasColumnName("source_branch_id").IsRequired();
        builder.Property(r => r.TargetBranchId).HasColumnName("target_branch_id").IsRequired();
        builder.Property(r => r.Amount).HasColumnName("amount").HasPrecision(18, 2).IsRequired();
        builder.Property(r => r.ReversalDate).HasColumnName("reversal_date").IsRequired();
        builder.Property(r => r.Reason).HasColumnName("reason").HasMaxLength(CustomerPaymentAllocationReversal.MaxReasonLength).IsRequired();
        builder.Property(r => r.ReversedBy).HasColumnName("reversed_by");
        builder.Property(r => r.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();

        builder.HasIndex(r => new { r.TenantId, r.CustomerPaymentAllocationId })
            .HasDatabaseName("ux_custpayallocrev_allocation")
            .IsUnique();

        builder.HasIndex(r => new { r.TenantId, r.CustomerAccountPaymentId })
            .HasDatabaseName("ix_custpayallocrev_payment");

        builder.HasIndex(r => new { r.TenantId, r.SaleId })
            .HasFilter("sale_id IS NOT NULL")
            .HasDatabaseName("ix_custpayallocrev_sale");

        builder.HasIndex(r => new { r.TenantId, r.CustomerUdhaariId })
            .HasFilter("customer_udhaari_id IS NOT NULL")
            .HasDatabaseName("ix_custpayallocrev_udhaari");

        builder.HasIndex(r => new { r.TenantId, r.CustomerId })
            .HasDatabaseName("ix_custpayallocrev_customer");

        builder.HasOne<Customer>().WithMany().HasForeignKey(r => r.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CustomerPaymentAllocation>().WithMany().HasForeignKey(r => r.CustomerPaymentAllocationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CustomerAccountPayment>().WithMany().HasForeignKey(r => r.CustomerAccountPaymentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Sale>().WithMany().HasForeignKey(r => r.SaleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CustomerUdhaari>().WithMany().HasForeignKey(r => r.CustomerUdhaariId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>().WithMany().HasForeignKey(r => r.SourceBranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>().WithMany().HasForeignKey(r => r.TargetBranchId).OnDelete(DeleteBehavior.Restrict);
    }
}
