using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class CustomerUdhaariReversalConfiguration : IEntityTypeConfiguration<CustomerUdhaariReversal>
{
    public void Configure(EntityTypeBuilder<CustomerUdhaariReversal> builder)
    {
        builder.ToTable("customer_udhaari_reversals", t =>
        {
            t.HasCheckConstraint("ck_customer_udhaari_reversals_amount", "amount > 0");
        });

        builder.HasKey(r => r.Id);

        builder.Property(r => r.Id).HasColumnName("id");
        builder.Property(r => r.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(r => r.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(r => r.CustomerId).HasColumnName("customer_id").IsRequired();
        builder.Property(r => r.CustomerUdhaariId).HasColumnName("customer_udhaari_id").IsRequired();
        builder.Property(r => r.Amount).HasColumnName("amount").HasPrecision(18, 2).IsRequired();
        builder.Property(r => r.ReversalDate).HasColumnName("reversal_date").IsRequired();
        builder.Property(r => r.Reason).HasColumnName("reason").HasMaxLength(CustomerUdhaariReversal.MaxReasonLength).IsRequired();
        builder.Property(r => r.PaymentAccountId).HasColumnName("payment_account_id");
        builder.Property(r => r.ReversedBy).HasColumnName("reversed_by").IsRequired();
        builder.Property(r => r.ReversedAt).HasColumnName("reversed_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(r => r.DeviceId).HasColumnName("device_id").HasMaxLength(128);
        builder.Property(r => r.OperationId).HasColumnName("operation_id").HasMaxLength(128);
        builder.Property(r => r.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(128);

        builder.HasIndex(r => new { r.TenantId, r.CustomerUdhaariId })
            .HasDatabaseName("ux_customer_udhaari_rev_original")
            .IsUnique();

        builder.HasIndex(r => new { r.TenantId, r.OperationId })
            .HasDatabaseName("ux_customer_udhaari_rev_operation_id")
            .HasFilter("operation_id IS NOT NULL")
            .IsUnique();

        builder.HasIndex(r => new { r.TenantId, r.BranchId, r.ReversalDate })
            .HasDatabaseName("ix_customer_udhaari_rev_branch_date");

        builder.HasOne<Tenant>().WithMany().HasForeignKey(r => r.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>().WithMany().HasForeignKey(r => r.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Customer>().WithMany().HasForeignKey(r => r.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CustomerUdhaari>().WithMany().HasForeignKey(r => r.CustomerUdhaariId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<FinancialAccount>().WithMany().HasForeignKey(r => r.PaymentAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(r => r.ReversedBy).OnDelete(DeleteBehavior.Restrict);
    }
}
