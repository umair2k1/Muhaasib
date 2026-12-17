using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class WarrantyRegistrationConfiguration : IEntityTypeConfiguration<WarrantyRegistration>
{
    public void Configure(EntityTypeBuilder<WarrantyRegistration> builder)
    {
        builder.ToTable("warranty_registrations");

        builder.HasKey(w => w.Id);

        builder.Property(w => w.Id)
            .HasColumnName("id");

        builder.Property(w => w.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(w => w.BranchId)
            .HasColumnName("branch_id")
            .IsRequired();

        builder.Property(w => w.SaleId)
            .HasColumnName("sale_id")
            .IsRequired();

        builder.Property(w => w.SaleItemId)
            .HasColumnName("sale_item_id")
            .IsRequired();

        builder.Property(w => w.UnitIndex)
            .HasColumnName("unit_index")
            .IsRequired();

        builder.Property(w => w.ProductId)
            .HasColumnName("product_id")
            .IsRequired();

        builder.Property(w => w.ProductVariantId)
            .HasColumnName("product_variant_id");

        builder.Property(w => w.CustomerId)
            .HasColumnName("customer_id");

        builder.Property(w => w.CustomerNameSnapshot)
            .HasColumnName("customer_name_snapshot");

        builder.Property(w => w.InventoryImeiId)
            .HasColumnName("inventory_imei_id");

        builder.Property(w => w.SerialNumber)
            .HasColumnName("serial_number")
            .HasMaxLength(100);

        builder.Property(w => w.SerialStatus)
            .HasColumnName("serial_status")
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(w => w.WarrantyStatus)
            .HasColumnName("warranty_status")
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(w => w.WarrantyMonths)
            .HasColumnName("warranty_months");

        builder.Property(w => w.RequiresSerialForWarranty)
            .HasColumnName("requires_serial_for_warranty")
            .HasDefaultValue(true)
            .IsRequired();

        builder.Property(w => w.WarrantyStartDate)
            .HasColumnName("warranty_start_date");

        builder.Property(w => w.WarrantyEndDate)
            .HasColumnName("warranty_end_date");

        builder.Property(w => w.SerialRegisteredByUserId)
            .HasColumnName("serial_registered_by_user_id");

        builder.Property(w => w.SerialRegisteredAt)
            .HasColumnName("serial_registered_at");

        builder.Property(w => w.WarrantyActivatedByUserId)
            .HasColumnName("warranty_activated_by_user_id");

        builder.Property(w => w.WarrantyActivatedAt)
            .HasColumnName("warranty_activated_at");

        builder.Property(w => w.LastUpdatedByUserId)
            .HasColumnName("last_updated_by_user_id");

        builder.Property(w => w.LastUpdatedAt)
            .HasColumnName("last_updated_at")
            .IsRequired();

        builder.Property(w => w.CreatedAt)
            .HasColumnName("created_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Property(w => w.RowVersion)
            .HasColumnName("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsConcurrencyToken();

        builder.HasIndex(w => new { w.SaleItemId, w.UnitIndex })
            .IsUnique()
            .HasDatabaseName("ux_warranty_registrations_sale_item_unit");

        builder.HasIndex(w => new { w.TenantId, w.SerialStatus, w.BranchId })
            .HasDatabaseName("ix_warranty_registrations_serial_status");

        builder.HasIndex(w => new { w.TenantId, w.SaleId })
            .HasDatabaseName("ix_warranty_registrations_sale");

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(w => w.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Sale>()
            .WithMany()
            .HasForeignKey(w => w.SaleId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<SaleItem>()
            .WithMany()
            .HasForeignKey(w => w.SaleItemId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Product>()
            .WithMany()
            .HasForeignKey(w => w.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(w => w.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<InventoryImei>()
            .WithMany()
            .HasForeignKey(w => w.InventoryImeiId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
