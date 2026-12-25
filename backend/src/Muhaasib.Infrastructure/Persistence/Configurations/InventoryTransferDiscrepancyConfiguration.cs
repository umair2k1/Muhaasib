using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class InventoryTransferDiscrepancyConfiguration : IEntityTypeConfiguration<InventoryTransferDiscrepancy>
{
    public void Configure(EntityTypeBuilder<InventoryTransferDiscrepancy> builder)
    {
        builder.ToTable("inventory_transfer_discrepancies");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.TransferId).HasColumnName("transfer_id").IsRequired();
        builder.Property(x => x.TransferReceiptId).HasColumnName("transfer_receipt_id");
        builder.Property(x => x.FromBranchId).HasColumnName("from_branch_id").IsRequired();
        builder.Property(x => x.ToBranchId).HasColumnName("to_branch_id").IsRequired();
        builder.Property(x => x.ProductId).HasColumnName("product_id").IsRequired();
        builder.Property(x => x.ProductVariantId).HasColumnName("product_variant_id");
        builder.Property(x => x.DiscrepancyType).HasColumnName("discrepancy_type").HasMaxLength(32).IsRequired();
        builder.Property(x => x.Qty).HasColumnName("qty").HasPrecision(18, 3).IsRequired();
        builder.Property(x => x.UnitCost).HasColumnName("unit_cost").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(500).IsRequired();
        builder.Property(x => x.RecordedBy).HasColumnName("recorded_by").IsRequired();
        builder.Property(x => x.RecordedAt).HasColumnName("recorded_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.DeviceId).HasColumnName("device_id").HasMaxLength(128);
        builder.Property(x => x.OperationId).HasColumnName("operation_id").HasMaxLength(128);

        builder.HasIndex(x => new { x.TenantId, x.TransferId })
            .HasDatabaseName("ix_transfer_discrepancies_tenant_transfer");

        builder.HasOne<InventoryTransfer>()
            .WithMany()
            .HasForeignKey(x => x.TransferId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<InventoryTransferReceipt>()
            .WithMany()
            .HasForeignKey(x => x.TransferReceiptId)
            .OnDelete(DeleteBehavior.Restrict);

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
