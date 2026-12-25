using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class InventoryMovementConfiguration : IEntityTypeConfiguration<InventoryMovement>
{
    public void Configure(EntityTypeBuilder<InventoryMovement> builder)
    {
        builder.ToTable("inventory_movements");

        builder.HasKey(im => im.Id);

        builder.Property(im => im.Id)
            .HasColumnName("id")
            .ValueGeneratedOnAdd();

        builder.Property(im => im.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(im => im.BranchId)
            .HasColumnName("branch_id")
            .IsRequired();

        builder.Property(im => im.ProductId)
            .HasColumnName("product_id")
            .IsRequired();

        builder.Property(im => im.ProductVariantId)
            .HasColumnName("product_variant_id");

        builder.Property(im => im.ImeiId)
            .HasColumnName("imei_id");

        builder.Property(im => im.MovementType)
            .HasColumnName("movement_type")
            .IsRequired();

        builder.Property(im => im.QtyDelta)
            .HasColumnName("qty_delta")
            .HasPrecision(18, 3)
            .IsRequired();

        builder.Property(im => im.UnitCost)
            .HasColumnName("unit_cost")
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(im => im.RefType)
            .HasColumnName("ref_type")
            .IsRequired();

        builder.Property(im => im.RefId)
            .HasColumnName("ref_id")
            .IsRequired();

        builder.Property(im => im.CreatedAt)
            .HasColumnName("created_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Property(im => im.CreatedBy)
            .HasColumnName("created_by");

        builder.Property(im => im.DeviceId)
            .HasColumnName("device_id")
            .HasMaxLength(128);

        builder.Property(im => im.OperationId)
            .HasColumnName("operation_id")
            .HasMaxLength(128);

        builder.HasIndex(im => new { im.TenantId, im.BranchId, im.ProductId })
            .HasDatabaseName("ix_movements_tenant_branch_product");

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(im => im.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Product>()
            .WithMany()
            .HasForeignKey(im => im.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
