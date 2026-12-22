using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Catalog;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("products");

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
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(p => p.SellPrice)
            .HasColumnName("sell_price")
            .HasPrecision(18, 2)
            .IsRequired();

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
