using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class BranchInventoryConfiguration : IEntityTypeConfiguration<BranchInventory>
{
    public void Configure(EntityTypeBuilder<BranchInventory> builder)
    {
        builder.ToTable("branch_inventory");

        builder.HasKey(bi => bi.Id);

        builder.Property(bi => bi.Id)
            .HasColumnName("id");

        builder.Property(bi => bi.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(bi => bi.BranchId)
            .HasColumnName("branch_id")
            .IsRequired();

        builder.Property(bi => bi.ProductId)
            .HasColumnName("product_id")
            .IsRequired();

        builder.Property(bi => bi.ProductVariantId)
            .HasColumnName("product_variant_id");

        builder.Property(bi => bi.StockQty)
            .HasColumnName("stock_qty")
            .HasPrecision(18, 3)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(bi => bi.InTransitQty)
            .HasColumnName("in_transit_qty")
            .HasPrecision(18, 3)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(bi => bi.DamagedQty)
            .HasColumnName("damaged_qty")
            .HasPrecision(18, 3)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(bi => bi.CostPrice)
            .HasColumnName("cost_price")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(bi => bi.SellPriceOverride)
            .HasColumnName("sell_price_override")
            .HasPrecision(18, 2);

        builder.Property(bi => bi.LowStockThreshold)
            .HasColumnName("low_stock_threshold")
            .HasPrecision(18, 3)
            .HasDefaultValue(3m)
            .ValueGeneratedNever()
            .IsRequired();

        builder.HasIndex(bi => new { bi.TenantId, bi.BranchId, bi.ProductId })
            .IsUnique()
            .HasFilter("product_variant_id IS NULL")
            .HasDatabaseName("ux_branch_inventory_tenant_branch_product_no_variant");

        builder.HasIndex(bi => new { bi.TenantId, bi.BranchId, bi.ProductVariantId })
            .IsUnique()
            .HasFilter("product_variant_id IS NOT NULL")
            .HasDatabaseName("ux_branch_inventory_tenant_branch_variant");

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(bi => bi.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Product>()
            .WithMany()
            .HasForeignKey(bi => bi.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ProductVariant>()
            .WithMany()
            .HasForeignKey(bi => bi.ProductVariantId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
