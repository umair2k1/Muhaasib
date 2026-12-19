using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Customers;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.ToTable("customers", t =>
        {
            t.HasCheckConstraint("ck_customers_labels_is_array", "jsonb_typeof(labels) = 'array'");
            t.HasCheckConstraint(
                "ck_customers_credit_limit_breach_mode",
                "credit_limit_breach_mode IS NULL OR credit_limit_breach_mode IN ('WARN_ONLY', 'REQUIRE_OWNER_APPROVAL', 'HARD_BLOCK')");
        });

        builder.HasKey(c => c.Id);

        builder.Property(c => c.Id)
            .HasColumnName("id");

        builder.Property(c => c.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(c => c.Name)
            .HasColumnName("name")
            .IsRequired();

        builder.Property(c => c.Phone)
            .HasColumnName("phone");

        builder.Property(c => c.Gstin)
            .HasColumnName("gstin");

        builder.Property(c => c.Address)
            .HasColumnName("address");

        builder.Property(c => c.Labels)
            .HasJsonbStringList("labels");

        builder.Property(c => c.TotalPurchases)
            .HasColumnName("total_purchases")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(c => c.CreditLimit)
            .HasColumnName("credit_limit")
            .HasPrecision(18, 2);

        builder.Property(c => c.CreditLimitBreachMode)
            .HasColumnName("credit_limit_breach_mode")
            .HasMaxLength(32);

        builder.Property(c => c.CreatedAt)
            .HasColumnName("created_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Property(c => c.DesktopId)
            .HasColumnName("desktop_id");

        builder.HasIndex(c => new { c.TenantId, c.DesktopId })
            .HasDatabaseName("ix_customers_tenant_desktop_id")
            .HasFilter("desktop_id IS NOT NULL");

        builder.HasIndex(c => new { c.TenantId, c.Phone })
            .HasDatabaseName("ix_customers_tenant_phone");
    }
}
