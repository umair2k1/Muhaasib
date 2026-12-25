using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class InventoryTransferReceiptConfiguration : IEntityTypeConfiguration<InventoryTransferReceipt>
{
    public void Configure(EntityTypeBuilder<InventoryTransferReceipt> builder)
    {
        builder.ToTable("inventory_transfer_receipts");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.TransferId).HasColumnName("transfer_id").IsRequired();
        builder.Property(x => x.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(x => x.ReceivedQty).HasColumnName("received_qty").HasPrecision(18, 3).HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.DamagedQty).HasColumnName("damaged_qty").HasPrecision(18, 3).HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.ShortQty).HasColumnName("short_qty").HasPrecision(18, 3).HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.Notes).HasColumnName("notes").HasMaxLength(1000);
        builder.Property(x => x.ReceivedBy).HasColumnName("received_by").IsRequired();
        builder.Property(x => x.ReceivedAt).HasColumnName("received_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.DeviceId).HasColumnName("device_id").HasMaxLength(128);
        builder.Property(x => x.OperationId).HasColumnName("operation_id").HasMaxLength(128);

        builder.HasIndex(x => new { x.TenantId, x.TransferId })
            .HasDatabaseName("ix_transfer_receipts_tenant_transfer");

        builder.HasOne<InventoryTransfer>()
            .WithMany()
            .HasForeignKey(x => x.TransferId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(x => x.BranchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
