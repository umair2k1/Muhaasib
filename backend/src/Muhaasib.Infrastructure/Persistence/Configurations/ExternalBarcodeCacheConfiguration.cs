using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Catalog;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class ExternalBarcodeCacheConfiguration : IEntityTypeConfiguration<ExternalBarcodeCache>
{
    public void Configure(EntityTypeBuilder<ExternalBarcodeCache> builder)
    {
        builder.ToTable("external_barcode_cache", t =>
            t.HasCheckConstraint("ck_external_barcode_cache_mrp_non_negative", "mrp IS NULL OR mrp >= 0"));

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.NormalizedBarcode).HasColumnName("normalized_barcode").HasMaxLength(ExternalBarcodeCache.MaxBarcodeLength).IsRequired();
        builder.Property(x => x.RawBarcode).HasColumnName("raw_barcode").HasMaxLength(ExternalBarcodeCache.MaxBarcodeLength).IsRequired();
        builder.Property(x => x.Found).HasColumnName("found").IsRequired();
        builder.Property(x => x.ProductName).HasColumnName("product_name").HasMaxLength(ExternalBarcodeCache.MaxProductNameLength);
        builder.Property(x => x.Brand).HasColumnName("brand").HasMaxLength(ExternalBarcodeCache.MaxBrandLength);
        builder.Property(x => x.CategoryHint).HasColumnName("category_hint").HasMaxLength(ExternalBarcodeCache.MaxCategoryHintLength);
        builder.Property(x => x.SubCategory).HasColumnName("sub_category").HasMaxLength(ExternalBarcodeCache.MaxSubCategoryLength);
        builder.Property(x => x.Manufacturer).HasColumnName("manufacturer").HasMaxLength(ExternalBarcodeCache.MaxManufacturerLength);
        builder.Property(x => x.CountryOfOrigin).HasColumnName("country_of_origin").HasMaxLength(ExternalBarcodeCache.MaxCountryLength);
        builder.Property(x => x.QuantityLabel).HasColumnName("quantity_label").HasMaxLength(ExternalBarcodeCache.MaxQuantityLabelLength);
        builder.Property(x => x.SuggestedHsnCode).HasColumnName("suggested_hsn_code").HasMaxLength(ExternalBarcodeCache.MaxHsnLength);
        builder.Property(x => x.SuggestedGstRate).HasColumnName("suggested_gst_rate").HasPrecision(5, 2);
        builder.Property(x => x.HsnFromProvider).HasColumnName("hsn_from_provider").HasDefaultValue(false).IsRequired();
        builder.Property(x => x.Mrp).HasColumnName("mrp").HasPrecision(18, 2);
        builder.Property(x => x.IsVerified).HasColumnName("is_verified");
        builder.Property(x => x.SourceProvider).HasColumnName("source_provider").HasMaxLength(ExternalBarcodeCache.MaxProviderLength).IsRequired();
        builder.Property(x => x.FetchedAt).HasColumnName("fetched_at").IsRequired();
        builder.Property(x => x.ExpiresAt).HasColumnName("expires_at").IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.NormalizedBarcode })
            .IsUnique()
            .HasDatabaseName("ux_external_barcode_cache_tenant_barcode");
    }
}
