using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class InventoryCostPoolConfiguration : IEntityTypeConfiguration<InventoryCostPool>
{
    public void Configure(EntityTypeBuilder<InventoryCostPool> builder)
    {
        builder.ToTable("inventory_cost_pools");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id");

        builder.Property(x => x.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(x => x.ProductId)
            .HasColumnName("product_id")
            .IsRequired();

        builder.Property(x => x.ProductVariantId)
            .HasColumnName("product_variant_id");

        builder.Property(x => x.TotalQty)
            .HasColumnName("total_qty")
            .HasPrecision(18, 3)
            .HasDefaultValue(0)
            .IsRequired();

        builder.Property(x => x.AverageUnitCost)
            .HasColumnName("average_unit_cost")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.LastRecognizedUnitCost)
            .HasColumnName("last_recognized_unit_cost")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Property(x => x.RowVersion)
            .HasColumnName("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsConcurrencyToken();

        builder.HasIndex(x => new { x.TenantId, x.ProductId })
            .IsUnique()
            .HasFilter("product_variant_id IS NULL")
            .HasDatabaseName("ux_inventory_cost_pools_tenant_product_no_variant");

        builder.HasIndex(x => new { x.TenantId, x.ProductVariantId })
            .IsUnique()
            .HasFilter("product_variant_id IS NOT NULL")
            .HasDatabaseName("ux_inventory_cost_pools_tenant_variant");

        builder.HasOne<Product>()
            .WithMany()
            .HasForeignKey(x => x.ProductId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<ProductVariant>()
            .WithMany()
            .HasForeignKey(x => x.ProductVariantId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
