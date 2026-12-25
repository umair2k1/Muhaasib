using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Inventory;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class StockCountLineConfiguration : IEntityTypeConfiguration<StockCountLine>
{
    public void Configure(EntityTypeBuilder<StockCountLine> builder)
    {
        builder.ToTable("stock_count_lines");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.SessionId).HasColumnName("session_id").IsRequired();
        builder.Property(x => x.ProductId).HasColumnName("product_id").IsRequired();
        builder.Property(x => x.ProductVariantId).HasColumnName("product_variant_id");
        builder.Property(x => x.SystemQty).HasColumnName("system_qty").HasPrecision(18, 3).IsRequired();
        builder.Property(x => x.CountedQty).HasColumnName("counted_qty").HasPrecision(18, 3).IsRequired();
        builder.Property(x => x.UnitCost).HasColumnName("unit_cost").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.Notes).HasColumnName("notes").HasMaxLength(300);

        builder.Ignore(x => x.VarianceQty);
        builder.Ignore(x => x.VarianceValue);

        builder.HasIndex(x => new { x.TenantId, x.SessionId, x.ProductId })
            .IsUnique()
            .HasFilter("product_variant_id IS NULL")
            .HasDatabaseName("ux_stock_count_lines_session_product_no_variant");

        builder.HasIndex(x => new { x.TenantId, x.SessionId, x.ProductVariantId })
            .IsUnique()
            .HasFilter("product_variant_id IS NOT NULL")
            .HasDatabaseName("ux_stock_count_lines_session_variant");

        builder.HasOne<Product>()
            .WithMany()
            .HasForeignKey(x => x.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ProductVariant>()
            .WithMany()
            .HasForeignKey(x => x.ProductVariantId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
