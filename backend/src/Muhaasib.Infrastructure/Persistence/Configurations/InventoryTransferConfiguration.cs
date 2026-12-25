using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class InventoryTransferConfiguration : IEntityTypeConfiguration<InventoryTransfer>
{
    public void Configure(EntityTypeBuilder<InventoryTransfer> builder)
    {
        builder.ToTable("inventory_transfers");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id");

        builder.Property(x => x.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(x => x.FromBranchId)
            .HasColumnName("from_branch_id")
            .IsRequired();

        builder.Property(x => x.ToBranchId)
            .HasColumnName("to_branch_id")
            .IsRequired();

        builder.Property(x => x.ProductId)
            .HasColumnName("product_id")
            .IsRequired();

        builder.Property(x => x.ProductVariantId)
            .HasColumnName("product_variant_id");

        builder.Property(x => x.Qty)
            .HasColumnName("qty")
            .HasPrecision(18, 3)
            .IsRequired();

        builder.Property(x => x.ReceivedQty)
            .HasColumnName("received_qty")
            .HasPrecision(18, 3)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.DamagedQty)
            .HasColumnName("damaged_qty")
            .HasPrecision(18, 3)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.ShortQty)
            .HasColumnName("short_qty")
            .HasPrecision(18, 3)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Ignore(x => x.RemainingInTransitQty);

        builder.Property(x => x.UnitCost)
            .HasColumnName("unit_cost")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .IsRequired();

        builder.Property(x => x.ImeiIds)
            .HasColumnName("imei_ids")
            .HasColumnType("uuid[]");

        builder.Property(x => x.CreatedBy)
            .HasColumnName("created_by")
            .IsRequired();

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Property(x => x.DispatchedBy)
            .HasColumnName("dispatched_by");

        builder.Property(x => x.DispatchedAt)
            .HasColumnName("dispatched_at");

        builder.Property(x => x.ReceivedBy)
            .HasColumnName("received_by");

        builder.Property(x => x.ReceivedAt)
            .HasColumnName("received_at");

        builder.Property(x => x.ClosedBy)
            .HasColumnName("closed_by");

        builder.Property(x => x.ClosedAt)
            .HasColumnName("closed_at");

        builder.Property(x => x.CloseReason)
            .HasColumnName("close_reason")
            .HasMaxLength(500);

        builder.Property(x => x.DeviceId)
            .HasColumnName("device_id")
            .HasMaxLength(128);

        builder.Property(x => x.OperationId)
            .HasColumnName("operation_id")
            .HasMaxLength(128);

        builder.Property(x => x.ReceivedDeviceId)
            .HasColumnName("received_device_id")
            .HasMaxLength(128);

        builder.Property(x => x.ReceivedOperationId)
            .HasColumnName("received_operation_id")
            .HasMaxLength(128);

        builder.HasIndex(x => new { x.TenantId, x.FromBranchId })
            .HasDatabaseName("ix_transfers_tenant_from_branch");

        builder.HasIndex(x => new { x.TenantId, x.ToBranchId })
            .HasDatabaseName("ix_transfers_tenant_to_branch");

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(x => x.FromBranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(x => x.ToBranchId)
            .OnDelete(DeleteBehavior.Restrict);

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
