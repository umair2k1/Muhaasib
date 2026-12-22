using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class CustomerSavingsAccountConfiguration : IEntityTypeConfiguration<CustomerSavingsAccount>
{
    public void Configure(EntityTypeBuilder<CustomerSavingsAccount> builder)
    {
        builder.ToTable("customer_savings_accounts", t =>
        {
            t.HasCheckConstraint(
                "ck_customer_savings_accounts_status",
                "status IN ('Active', 'Closed')");
            t.HasCheckConstraint(
                "ck_customer_savings_accounts_closed_at",
                "(status = 'Closed' AND closed_at IS NOT NULL) OR (status = 'Active' AND closed_at IS NULL)");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.CustomerId).HasColumnName("customer_id").IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
        builder.Property(x => x.EnrolledAt).HasColumnName("enrolled_at").IsRequired();
        builder.Property(x => x.ClosedAt).HasColumnName("closed_at");
        builder.Property(x => x.CreatedByUserId).HasColumnName("created_by_user_id").IsRequired();
        builder.Property(x => x.CreatedByDeviceId).HasColumnName("created_by_device_id").HasMaxLength(SavingsLimits.MaxDeviceIdLength);
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.RowVersion).HasColumnName("xmin").IsRowVersion();

        builder.HasIndex(x => new { x.TenantId, x.CustomerId })
            .IsUnique()
            .HasDatabaseName("ux_customer_savings_accounts_tenant_customer");
        builder.HasIndex(x => new { x.TenantId, x.Status })
            .HasDatabaseName("ix_customer_savings_accounts_tenant_status");

        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
