using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class SaleExchangeConfiguration : IEntityTypeConfiguration<SaleExchange>
{
    public void Configure(EntityTypeBuilder<SaleExchange> builder)
    {
        builder.ToTable("sale_exchanges");

        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasColumnName("id");
        builder.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(e => e.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(e => e.OriginalSaleId).HasColumnName("original_sale_id").IsRequired();
        builder.Property(e => e.ReplacementSaleId).HasColumnName("replacement_sale_id").IsRequired();
        builder.Property(e => e.ReturnBranchId).HasColumnName("return_branch_id").IsRequired();
        builder.Property(e => e.ReturnAmount).HasColumnName("return_amount").HasPrecision(18, 2).IsRequired();
        builder.Property(e => e.ReplacementAmount).HasColumnName("replacement_amount").HasPrecision(18, 2).IsRequired();
        builder.Property(e => e.NetDifference).HasColumnName("net_difference").HasPrecision(18, 2).IsRequired();
        builder.Property(e => e.Direction).HasColumnName("direction").HasMaxLength(32).IsRequired();
        builder.Property(e => e.SettlementAmount).HasColumnName("settlement_amount").HasPrecision(18, 2).IsRequired();
        builder.Property(e => e.SettlementPaymentMode).HasColumnName("settlement_payment_mode").HasMaxLength(32);
        builder.Property(e => e.Reason).HasColumnName("reason").HasMaxLength(500).IsRequired();
        builder.Property(e => e.CreatedBy).HasColumnName("created_by").IsRequired();
        builder.Property(e => e.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(e => e.DeviceId).HasColumnName("device_id").HasMaxLength(128);
        builder.Property(e => e.OperationId).HasColumnName("operation_id").HasMaxLength(128);

        builder.HasIndex(e => new { e.TenantId, e.OriginalSaleId })
            .HasDatabaseName("ix_sale_exchanges_tenant_original_sale");
        builder.HasIndex(e => new { e.TenantId, e.ReplacementSaleId })
            .IsUnique()
            .HasDatabaseName("ux_sale_exchanges_tenant_replacement_sale");
        builder.HasIndex(e => new { e.TenantId, e.BranchId, e.CreatedAt })
            .HasDatabaseName("ix_sale_exchanges_tenant_branch_created");

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(e => e.BranchId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(e => e.ReturnBranchId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Sale>()
            .WithMany()
            .HasForeignKey(e => e.OriginalSaleId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Sale>()
            .WithMany()
            .HasForeignKey(e => e.ReplacementSaleId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(e => e.Items)
            .WithOne()
            .HasForeignKey(i => i.SaleExchangeId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(e => e.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public class SaleExchangeItemConfiguration : IEntityTypeConfiguration<SaleExchangeItem>
{
    public void Configure(EntityTypeBuilder<SaleExchangeItem> builder)
    {
        builder.ToTable("sale_exchange_items");

        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).HasColumnName("id");
        builder.Property(i => i.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(i => i.SaleExchangeId).HasColumnName("sale_exchange_id").IsRequired();
        builder.Property(i => i.OriginalSaleItemId).HasColumnName("original_sale_item_id").IsRequired();
        builder.Property(i => i.ProductId).HasColumnName("product_id");
        builder.Property(i => i.Qty).HasColumnName("qty").HasPrecision(18, 3).IsRequired();
        builder.Property(i => i.ReturnAmount).HasColumnName("return_amount").HasPrecision(18, 2).IsRequired();
        builder.Property(i => i.IsDamaged).HasColumnName("is_damaged").HasDefaultValue(false).IsRequired();

        builder.HasIndex(i => new { i.TenantId, i.SaleExchangeId })
            .HasDatabaseName("ix_sale_exchange_items_exchange");
        builder.HasIndex(i => new { i.TenantId, i.OriginalSaleItemId })
            .HasDatabaseName("ix_sale_exchange_items_original_item");

        builder.HasOne<SaleItem>()
            .WithMany()
            .HasForeignKey(i => i.OriginalSaleItemId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
