using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class LocationTypeDefinitionConfiguration : IEntityTypeConfiguration<LocationTypeDefinition>
{
    public void Configure(EntityTypeBuilder<LocationTypeDefinition> builder)
    {
        builder.ToTable("location_types", t =>
        {
            t.HasCheckConstraint("ck_location_types_code", "code ~ '^[A-Za-z][A-Za-z0-9_-]{1,49}$'");
            t.HasCheckConstraint("ck_location_types_capability", "holds_inventory = true OR maintains_cash_balance = true");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");

        builder.Property(x => x.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(x => x.Code)
            .HasColumnName("code")
            .HasMaxLength(50)
            .IsRequired();

        builder.Property(x => x.Name)
            .HasColumnName("name")
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(x => x.MaintainsCashBalance)
            .HasColumnName("maintains_cash_balance")
            .HasDefaultValue(false)
            .IsRequired();

        builder.Property(x => x.HoldsInventory)
            .HasColumnName("holds_inventory")
            .HasDefaultValue(true)
            .IsRequired();

        builder.Property(x => x.IsBuiltIn)
            .HasColumnName("is_built_in")
            .HasDefaultValue(false)
            .IsRequired();

        builder.Property(x => x.IsActive)
            .HasColumnName("is_active")
            .HasDefaultValue(true)
            .IsRequired();

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.Code })
            .IsUnique()
            .HasDatabaseName("ux_location_types_tenant_code");

        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(x => x.TenantId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
