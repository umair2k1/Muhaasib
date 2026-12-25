using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class PendingStockDiscrepancyConfiguration : IEntityTypeConfiguration<PendingStockDiscrepancy>
{
    public void Configure(EntityTypeBuilder<PendingStockDiscrepancy> builder)
    {
        builder.ToTable("pending_stock_discrepancies");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(x => x.SaleId).HasColumnName("sale_id").IsRequired();
        builder.Property(x => x.SaleItemId).HasColumnName("sale_item_id").IsRequired();
        builder.Property(x => x.InvoiceNumber).HasColumnName("invoice_number").HasMaxLength(64).IsRequired();
        builder.Property(x => x.ProductId).HasColumnName("product_id").IsRequired();
        builder.Property(x => x.ProductVariantId).HasColumnName("product_variant_id");
        builder.Property(x => x.RequestedQty).HasColumnName("requested_qty").HasPrecision(18, 3).IsRequired();
        builder.Property(x => x.AvailableQtyBeforeSale).HasColumnName("available_qty_before_sale").HasPrecision(18, 3).IsRequired();
        builder.Property(x => x.ShortageQty).HasColumnName("shortage_qty").HasPrecision(18, 3).IsRequired();
        builder.Property(x => x.UnitCost).HasColumnName("unit_cost").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        builder.Property(x => x.IsOfflineSync).HasColumnName("is_offline_sync").IsRequired().HasDefaultValue(false);
        builder.Property(x => x.CreatedBy).HasColumnName("created_by").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired().HasDefaultValueSql("now()");
        builder.Property(x => x.DeviceId).HasColumnName("device_id").HasMaxLength(128);
        builder.Property(x => x.OperationId).HasColumnName("operation_id").HasMaxLength(128);
        builder.Property(x => x.ResolvedBy).HasColumnName("resolved_by");
        builder.Property(x => x.ResolvedAt).HasColumnName("resolved_at");
        builder.Property(x => x.ResolutionType).HasColumnName("resolution_type").HasMaxLength(32);
        builder.Property(x => x.ResolutionNotes).HasColumnName("resolution_notes").HasMaxLength(500);
        builder.Property(x => x.AdjustmentQty).HasColumnName("adjustment_qty").HasPrecision(18, 3);
        builder.Property(x => x.AdjustmentReferenceId).HasColumnName("adjustment_reference_id").HasMaxLength(128);

        builder.HasIndex(x => new { x.TenantId, x.BranchId, x.Status })
            .HasDatabaseName("ix_pending_stock_discrepancies_tenant_branch_status");
        builder.HasIndex(x => new { x.TenantId, x.SaleId })
            .HasDatabaseName("ix_pending_stock_discrepancies_tenant_sale");
        builder.HasIndex(x => new { x.TenantId, x.Status, x.CreatedAt })
            .HasDatabaseName("ix_pending_stock_discrepancies_tenant_status_created");
        builder.HasIndex(x => x.SaleItemId)
            .IsUnique()
            .HasDatabaseName("ux_pending_stock_discrepancies_sale_item");

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(x => x.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Sale>()
            .WithMany()
            .HasForeignKey(x => x.SaleId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<SaleItem>()
            .WithMany()
            .HasForeignKey(x => x.SaleItemId)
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
