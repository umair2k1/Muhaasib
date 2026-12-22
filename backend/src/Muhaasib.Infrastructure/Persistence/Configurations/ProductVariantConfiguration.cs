using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Catalog;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class ProductVariantConfiguration : IEntityTypeConfiguration<ProductVariant>
{
    public void Configure(EntityTypeBuilder<ProductVariant> builder)
    {
        builder.ToTable("product_variants");

        builder.HasKey(v => v.Id);

        builder.Property(v => v.Id).HasColumnName("id");
        builder.Property(v => v.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(v => v.ProductId).HasColumnName("product_id").IsRequired();
        builder.Property(v => v.Sku).HasColumnName("sku").HasMaxLength(64).IsRequired();
        builder.Property(v => v.Name).HasColumnName("name").HasMaxLength(150).IsRequired();
        builder.Property(v => v.SellPrice).HasColumnName("sell_price").HasPrecision(18, 2).IsRequired();
        builder.Property(v => v.WholesalePrice).HasColumnName("wholesale_price").HasPrecision(18, 2);
        builder.Property(v => v.MinimumSellingPrice).HasColumnName("minimum_selling_price").HasPrecision(18, 2);
        builder.Property(v => v.SavingsSpecialPrice).HasColumnName("savings_special_price").HasPrecision(18, 2);
        builder.Property(v => v.PurchasePrice).HasColumnName("purchase_price").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(v => v.AttributeValues).HasJsonbStringDictionary("attribute_values");
        builder.Property(v => v.IsDefault).HasColumnName("is_default").HasDefaultValue(false).IsRequired();
        builder.Property(v => v.IsActive).HasColumnName("is_active").HasDefaultValue(true).IsRequired();
        builder.Property(v => v.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(v => v.RowVersion).HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();

        builder.HasIndex(v => new { v.TenantId, v.ProductId })
            .HasDatabaseName("ix_product_variants_tenant_product");

        builder.HasIndex(v => new { v.TenantId, v.Sku })
            .IsUnique()
            .HasDatabaseName("ux_product_variants_tenant_sku");
    }
}
