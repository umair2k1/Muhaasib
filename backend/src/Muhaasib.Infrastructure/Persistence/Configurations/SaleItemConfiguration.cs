using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class SaleItemConfiguration : IEntityTypeConfiguration<SaleItem>
{
    public void Configure(EntityTypeBuilder<SaleItem> builder)
    {
        builder.ToTable("sale_items", t =>
        {
            t.HasCheckConstraint("ck_sale_items_entered_qty", "entered_qty IS NULL OR entered_qty > 0");
        });

        builder.HasKey(i => i.Id);

        builder.Property(i => i.Id)
            .HasColumnName("id");

        builder.Property(i => i.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(i => i.SaleId)
            .HasColumnName("sale_id")
            .IsRequired();

        builder.Property(i => i.ProductId)
            .HasColumnName("product_id");

        builder.Property(i => i.ProductVariantId)
            .HasColumnName("product_variant_id");

        builder.Property(i => i.PriceTier)
            .HasColumnName("price_tier")
            .HasMaxLength(20)
            .HasDefaultValue(PriceTier.Retail)
            .IsRequired();

        builder.Property(i => i.ItemName)
            .HasColumnName("item_name")
            .IsRequired();

        builder.Property(i => i.Category)
            .HasColumnName("category")
            .IsRequired();

        builder.Property(i => i.Qty)
            .HasColumnName("qty")
            .HasPrecision(18, 3)
            .IsRequired();

        builder.Property(i => i.UnitOfMeasureSnapshot)
            .HasColumnName("unit_of_measure_snapshot")
            .HasMaxLength(16)
            .HasDefaultValue("pcs")
            .IsRequired();

        builder.Property(i => i.EnteredQty)
            .HasColumnName("entered_qty")
            .HasPrecision(18, 3);

        builder.Property(i => i.EnteredUnit)
            .HasColumnName("entered_unit")
            .HasMaxLength(16);

        builder.Property(i => i.PricePerUnit)
            .HasColumnName("price_per_unit")
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(i => i.ListPricePerUnit)
            .HasColumnName("list_price_per_unit")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(i => i.DiscountAmount)
            .HasColumnName("discount_amount")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(i => i.DiscountPercent)
            .HasColumnName("discount_percent")
            .HasPrecision(5, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(i => i.PurchasePriceSnapshot)
            .HasColumnName("purchase_price_snapshot")
            .HasPrecision(18, 2);

        builder.Property(i => i.HsnSnapshot)
            .HasColumnName("hsn_snapshot");

        builder.Property(i => i.IsGift)
            .HasColumnName("is_gift")
            .HasDefaultValue(false)
            .IsRequired();

        builder.Property(i => i.Taxable)
            .HasColumnName("taxable")
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(i => i.Cgst)
            .HasColumnName("cgst")
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(i => i.Sgst)
            .HasColumnName("sgst")
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(i => i.Igst)
            .HasColumnName("igst")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(i => i.GstRateSnapshot)
            .HasColumnName("gst_rate_snapshot")
            .HasPrecision(5, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(i => i.Imei)
            .HasColumnName("imei");

        builder.Property(i => i.SerialStatus)
            .HasColumnName("serial_status")
            .HasMaxLength(32)
            .HasDefaultValue(SerialRegistrationStatus.NotRequired)
            .IsRequired();

        builder.Property(i => i.IsSavingsSpecialPriceApplied)
            .HasColumnName("is_savings_special_price_applied")
            .HasDefaultValue(false)
            .IsRequired();

        builder.Property(i => i.SavingsSpecialPriceSnapshot)
            .HasColumnName("savings_special_price_snapshot")
            .HasPrecision(18, 2);

        builder.HasIndex(i => new { i.TenantId, i.SaleId })
            .HasDatabaseName("ix_sale_items_sale");

        builder.HasIndex(i => new { i.TenantId, i.Imei })
            .HasDatabaseName("ix_sale_items_imei");

        builder.HasOne<Product>()
            .WithMany()
            .HasForeignKey(i => i.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
