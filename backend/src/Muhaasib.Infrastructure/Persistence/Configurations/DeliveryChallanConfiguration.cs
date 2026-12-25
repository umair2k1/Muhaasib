using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class DeliveryChallanConfiguration : IEntityTypeConfiguration<DeliveryChallan>
{
    public void Configure(EntityTypeBuilder<DeliveryChallan> builder)
    {
        builder.ToTable("delivery_challans", t =>
        {
            t.HasCheckConstraint("ck_delivery_challans_type",
                "challan_type IN ('OnApproval', 'JobWork', 'Transfer', 'SupplyBeforeInvoice', 'Other')");
            t.HasCheckConstraint("ck_delivery_challans_status",
                "status IN ('Issued', 'Converted', 'Cancelled')");
            t.HasCheckConstraint("ck_delivery_challans_totals",
                "total_qty >= 0 AND declared_value >= 0");
        });

        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).HasColumnName("id");
        builder.Property(d => d.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(d => d.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(d => d.ChallanNumber).HasColumnName("challan_number").HasMaxLength(32).IsRequired();
        builder.Property(d => d.ChallanDate).HasColumnName("challan_date").IsRequired();
        builder.Property(d => d.ChallanType).HasColumnName("challan_type").HasMaxLength(32).IsRequired();
        builder.Property(d => d.CustomerId).HasColumnName("customer_id");
        builder.Property(d => d.RecipientName).HasColumnName("recipient_name").HasMaxLength(200).IsRequired();
        builder.Property(d => d.RecipientGstin).HasColumnName("recipient_gstin").HasMaxLength(20);
        builder.Property(d => d.RecipientAddress).HasColumnName("recipient_address").HasMaxLength(500);
        builder.Property(d => d.PlaceOfSupplyStateCode).HasColumnName("place_of_supply_state_code").HasMaxLength(2);
        builder.Property(d => d.VehicleNumber).HasColumnName("vehicle_number").HasMaxLength(32);
        builder.Property(d => d.TransporterName).HasColumnName("transporter_name").HasMaxLength(150);
        builder.Property(d => d.Notes).HasColumnName("notes").HasMaxLength(1000);
        builder.Property(d => d.TotalQty).HasColumnName("total_qty").HasPrecision(18, 3).IsRequired();
        builder.Property(d => d.DeclaredValue).HasColumnName("declared_value").HasPrecision(18, 2).IsRequired();
        builder.Property(d => d.Status).HasColumnName("status").HasMaxLength(20).HasDefaultValue(DeliveryChallanStatus.Issued).IsRequired();
        builder.Property(d => d.ConvertedSaleId).HasColumnName("converted_sale_id");
        builder.Property(d => d.CreatedBy).HasColumnName("created_by").IsRequired();
        builder.Property(d => d.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(d => d.DeviceId).HasColumnName("device_id").HasMaxLength(128);
        builder.Property(d => d.OperationId).HasColumnName("operation_id").HasMaxLength(128);

        builder.HasIndex(d => new { d.TenantId, d.ChallanNumber })
            .IsUnique()
            .HasDatabaseName("uq_delivery_challans_tenant_number");
        builder.HasIndex(d => new { d.TenantId, d.BranchId, d.ChallanDate })
            .HasDatabaseName("ix_delivery_challans_tenant_branch_date");

        builder.HasOne<Branch>().WithMany().HasForeignKey(d => d.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Customer>().WithMany().HasForeignKey(d => d.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Sale>().WithMany().HasForeignKey(d => d.ConvertedSaleId).OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(d => d.Items)
            .WithOne()
            .HasForeignKey(i => i.DeliveryChallanId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(d => d.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public class DeliveryChallanItemConfiguration : IEntityTypeConfiguration<DeliveryChallanItem>
{
    public void Configure(EntityTypeBuilder<DeliveryChallanItem> builder)
    {
        builder.ToTable("delivery_challan_items", t =>
        {
            t.HasCheckConstraint("ck_delivery_challan_items_qty_value",
                "qty > 0 AND unit_value >= 0 AND line_total >= 0");
        });

        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).HasColumnName("id");
        builder.Property(i => i.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(i => i.DeliveryChallanId).HasColumnName("delivery_challan_id").IsRequired();
        builder.Property(i => i.ProductId).HasColumnName("product_id");
        builder.Property(i => i.ProductVariantId).HasColumnName("product_variant_id");
        builder.Property(i => i.ItemName).HasColumnName("item_name").HasMaxLength(200).IsRequired();
        builder.Property(i => i.HsnSnapshot).HasColumnName("hsn_snapshot").HasMaxLength(32);
        builder.Property(i => i.Qty).HasColumnName("qty").HasPrecision(18, 3).IsRequired();
        builder.Property(i => i.UnitValue).HasColumnName("unit_value").HasPrecision(18, 2).IsRequired();
        builder.Property(i => i.LineTotal).HasColumnName("line_total").HasPrecision(18, 2).IsRequired();
        builder.Property(i => i.Imei).HasColumnName("imei");

        builder.HasIndex(i => new { i.TenantId, i.DeliveryChallanId }).HasDatabaseName("ix_delivery_challan_items_dc");
        builder.HasOne<Product>().WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}
