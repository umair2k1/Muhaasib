using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class InventoryCostHistoryConfiguration : IEntityTypeConfiguration<InventoryCostHistory>
{
    public void Configure(EntityTypeBuilder<InventoryCostHistory> builder)
    {
        builder.ToTable("inventory_cost_history");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id");

        builder.Property(x => x.TenantId)
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(x => x.BranchId)
            .HasColumnName("branch_id")
            .IsRequired();

        builder.Property(x => x.ProductId)
            .HasColumnName("product_id")
            .IsRequired();

        builder.Property(x => x.ProductVariantId)
            .HasColumnName("product_variant_id");

        builder.Property(x => x.PurchaseId)
            .HasColumnName("purchase_id");

        builder.Property(x => x.PreviousAvgCost)
            .HasColumnName("previous_avg_cost")
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(x => x.NewAvgCost)
            .HasColumnName("new_avg_cost")
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(x => x.PreviousTotalQty)
            .HasColumnName("previous_total_qty")
            .HasPrecision(18, 3)
            .IsRequired();

        builder.Property(x => x.AddedQty)
            .HasColumnName("added_qty")
            .HasPrecision(18, 3)
            .IsRequired();

        builder.Property(x => x.NewTotalQty)
            .HasColumnName("new_total_qty")
            .HasPrecision(18, 3)
            .IsRequired();

        builder.Property(x => x.BasePurchaseRate)
            .HasColumnName("base_purchase_rate")
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(x => x.Freight)
            .HasColumnName("freight")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.PurchaseDiscount)
            .HasColumnName("purchase_discount")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.NonCreditableTax)
            .HasColumnName("non_creditable_tax")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.OtherAdjustments)
            .HasColumnName("other_adjustments")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.TotalLandedCost)
            .HasColumnName("total_landed_cost")
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(x => x.RecognizedUnitCost)
            .HasColumnName("recognized_unit_cost")
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Property(x => x.CreatedBy)
            .HasColumnName("created_by")
            .IsRequired();

        builder.Property(x => x.DeviceId)
            .HasColumnName("device_id")
            .HasMaxLength(128);

        builder.Property(x => x.OperationId)
            .HasColumnName("operation_id")
            .HasMaxLength(128);

        builder.HasIndex(x => new { x.TenantId, x.ProductId, x.ProductVariantId, x.CreatedAt })
            .HasDatabaseName("ix_inventory_cost_history_tenant_product_variant_created");

        builder.HasIndex(x => new { x.TenantId, x.PurchaseId })
            .HasDatabaseName("ix_inventory_cost_history_tenant_purchase");

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(x => x.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Product>()
            .WithMany()
            .HasForeignKey(x => x.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ProductVariant>()
            .WithMany()
            .HasForeignKey(x => x.ProductVariantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Purchase>()
            .WithMany()
            .HasForeignKey(x => x.PurchaseId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
