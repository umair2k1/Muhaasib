using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Catalog;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class ProductBarcodeConfiguration : IEntityTypeConfiguration<ProductBarcode>
{
    public void Configure(EntityTypeBuilder<ProductBarcode> builder)
    {
        builder.ToTable("product_barcodes");

        builder.HasKey(b => b.Id);

        builder.Property(b => b.Id).HasColumnName("id");
        builder.Property(b => b.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(b => b.ProductId).HasColumnName("product_id").IsRequired();
        builder.Property(b => b.ProductVariantId).HasColumnName("product_variant_id").IsRequired();
        builder.Property(b => b.Barcode).HasColumnName("barcode").HasMaxLength(64).IsRequired();
        builder.Property(b => b.NormalizedBarcode).HasColumnName("normalized_barcode").HasMaxLength(64).IsRequired();
        builder.Property(b => b.BarcodeType).HasColumnName("barcode_type").HasMaxLength(20).IsRequired();
        builder.Property(b => b.Format).HasColumnName("format").HasMaxLength(20).IsRequired();
        builder.Property(b => b.IsPrimary).HasColumnName("is_primary").HasDefaultValue(false).IsRequired();
        builder.Property(b => b.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(b => b.CreatedByUserId).HasColumnName("created_by_user_id");

        builder.HasIndex(b => new { b.TenantId, b.ProductVariantId })
            .HasDatabaseName("ix_product_barcodes_tenant_variant");

        builder.HasIndex(b => new { b.TenantId, b.NormalizedBarcode })
            .HasDatabaseName("ix_product_barcodes_tenant_normalized_barcode");

        builder.HasIndex(b => new { b.TenantId, b.ProductVariantId, b.NormalizedBarcode })
            .IsUnique()
            .HasDatabaseName("ux_product_barcodes_tenant_variant_barcode");

        builder.HasOne<Product>()
            .WithMany()
            .HasForeignKey(b => b.ProductId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<ProductVariant>()
            .WithMany()
            .HasForeignKey(b => b.ProductVariantId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
