using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Catalog;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("products", t =>
        {
            t.HasCheckConstraint("ck_products_serialized_no_decimal", "NOT (is_serialized AND allow_decimal_qty)");
            t.HasCheckConstraint("ck_products_mrp_non_negative", "mrp IS NULL OR mrp >= 0");
            t.HasCheckConstraint("ck_products_exchange_price_non_negative", "exchange_price IS NULL OR exchange_price >= 0");
            t.HasCheckConstraint(
                "ck_products_unit_of_measure",
                "unit_of_measure IN ('pcs','kg','g','L','ml','m','cm','box','pack','bag')");
            t.HasCheckConstraint(
                "ck_products_secondary_uom_pair",
                "(secondary_unit_of_measure IS NULL AND secondary_to_base_factor IS NULL) OR (secondary_unit_of_measure IS NOT NULL AND secondary_to_base_factor > 0 AND secondary_unit_of_measure <> unit_of_measure AND secondary_unit_of_measure IN ('pcs','kg','g','L','ml','m','cm','box','pack','bag'))");
        });

        builder.HasKey(p => p.Id);

        builder.Property(p => p.Id)
            .HasColumnName("id");

        builder.Property(p => p.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(p => p.Name)
            .HasColumnName("name")
            .IsRequired();

        builder.Property(p => p.CategoryId)
            .HasColumnName("category_id");

        builder.Property(p => p.Category)
            .HasColumnName("category")
            .HasMaxLength(100);

        builder.Property(p => p.SellPrice)
            .HasColumnName("sell_price")
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(p => p.Mrp)
            .HasColumnName("mrp")
            .HasPrecision(18, 2);

        builder.Property(p => p.ExchangePrice)
            .HasColumnName("exchange_price")
            .HasPrecision(18, 2);

        builder.Property(p => p.WholesalePrice)
            .HasColumnName("wholesale_price")
            .HasPrecision(18, 2);

        builder.Property(p => p.MinimumSellingPrice)
            .HasColumnName("minimum_selling_price")
            .HasPrecision(18, 2);

        builder.Property(p => p.SavingsSpecialPrice)
            .HasColumnName("savings_special_price")
            .HasPrecision(18, 2);

        builder.Property(p => p.PurchasePrice)
            .HasColumnName("purchase_price")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(p => p.GstRate)
            .HasColumnName("gst_rate")
            .HasPrecision(5, 2)
            .HasDefaultValue(18m)
            .IsRequired();

        builder.Property(p => p.IsTaxable)
            .HasColumnName("is_taxable")
            .HasDefaultValue(true)
            .IsRequired();

        builder.Property(p => p.HsnCode)
            .HasColumnName("hsn_code");

        builder.Property(p => p.Description)
            .HasColumnName("description");

        builder.Property(p => p.AttributeValues)
            .HasJsonbStringDictionary("attribute_values");

        builder.Property(p => p.IsActive)
            .HasColumnName("is_active")
            .HasDefaultValue(true)
            .IsRequired();

        builder.Property(p => p.IsSerialized)
            .HasColumnName("is_serialized")
            .HasDefaultValue(false)
            .IsRequired();

        builder.Property(p => p.WarrantyMonths)
            .HasColumnName("warranty_months");

        builder.Property(p => p.RequiresSerialForWarranty)
            .HasColumnName("requires_serial_for_warranty")
            .HasDefaultValue(true)
            .IsRequired();

        builder.Property(p => p.UnitOfMeasure)
            .HasColumnName("unit_of_measure")
            .HasMaxLength(16)
            .HasDefaultValue("pcs")
            .IsRequired();

        builder.Property(p => p.AllowDecimalQty)
            .HasColumnName("allow_decimal_qty")
            .HasDefaultValue(false)
            .IsRequired();

        builder.Property(p => p.SecondaryUnitOfMeasure)
            .HasColumnName("secondary_unit_of_measure")
            .HasMaxLength(16);

        builder.Property(p => p.SecondaryToBaseFactor)
            .HasColumnName("secondary_to_base_factor")
            .HasPrecision(18, 3);

        builder.Property(p => p.CreatedAt)
            .HasColumnName("created_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Property(p => p.RowVersion)
            .HasColumnName("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsConcurrencyToken();

        builder.HasOne<ProductCategory>()
            .WithMany()
            .HasForeignKey(p => p.CategoryId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasMany(p => p.Variants)
            .WithOne()
            .HasForeignKey(v => v.ProductId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(p => p.Variants).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(p => new { p.TenantId, p.CategoryId })
            .HasDatabaseName("ix_products_tenant_cat_id");

        builder.HasIndex(p => new { p.TenantId, p.Category })
            .HasDatabaseName("ix_products_tenant_cat");

        builder.HasIndex(p => new { p.TenantId, p.Name })
            .HasDatabaseName("ix_products_tenant_name");
    }
}
