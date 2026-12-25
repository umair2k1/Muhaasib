using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class CustomerSavingsGiftConfiguration : IEntityTypeConfiguration<CustomerSavingsGift>
{
    public void Configure(EntityTypeBuilder<CustomerSavingsGift> builder)
    {
        builder.ToTable("customer_savings_gifts", t =>
        {
            t.HasCheckConstraint(
                "ck_customer_savings_gifts_type",
                "gift_type IN ('WithPurchase', 'SpecialOccasion')");
            t.HasCheckConstraint(
                "ck_customer_savings_gifts_qty",
                "quantity > 0");
            t.HasCheckConstraint(
                "ck_customer_savings_gifts_value",
                "estimated_value >= 0");
            t.HasCheckConstraint(
                "ck_customer_savings_gifts_sale_link",
                "gift_type <> 'WithPurchase' OR sale_id IS NOT NULL");
            t.HasCheckConstraint(
                "ck_customer_savings_gifts_stock_product",
                "NOT stock_deducted OR product_id IS NOT NULL");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.SavingsAccountId).HasColumnName("savings_account_id").IsRequired();
        builder.Property(x => x.CustomerId).HasColumnName("customer_id").IsRequired();
        builder.Property(x => x.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(x => x.SaleId).HasColumnName("sale_id");
        builder.Property(x => x.GiftType).HasColumnName("gift_type").HasMaxLength(32).IsRequired();
        builder.Property(x => x.OccasionName).HasColumnName("occasion_name").HasMaxLength(SavingsLimits.MaxOccasionNameLength);
        builder.Property(x => x.ProductId).HasColumnName("product_id");
        builder.Property(x => x.ProductVariantId).HasColumnName("product_variant_id");
        builder.Property(x => x.ItemDescription).HasColumnName("item_description").HasMaxLength(SavingsLimits.MaxItemDescriptionLength).IsRequired();
        builder.Property(x => x.Quantity).HasColumnName("quantity").HasPrecision(18, 3).IsRequired();
        builder.Property(x => x.EstimatedValue).HasColumnName("estimated_value").HasPrecision(18, 2).IsRequired();
        builder.Property(x => x.StockDeducted).HasColumnName("stock_deducted").HasDefaultValue(false).IsRequired();
        builder.Property(x => x.Notes).HasColumnName("notes").HasMaxLength(SavingsLimits.MaxNotesLength);
        builder.Property(x => x.GivenDate).HasColumnName("given_date").IsRequired();
        builder.Property(x => x.RecordedByUserId).HasColumnName("recorded_by_user_id").IsRequired();
        builder.Property(x => x.DeviceId).HasColumnName("device_id").HasMaxLength(SavingsLimits.MaxDeviceIdLength);
        builder.Property(x => x.OperationId).HasColumnName("operation_id").HasMaxLength(SavingsLimits.MaxOperationIdLength);
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.CustomerId, x.GivenDate })
            .HasDatabaseName("ix_customer_savings_gifts_tenant_customer_date");
        builder.HasIndex(x => new { x.TenantId, x.BranchId, x.GivenDate })
            .HasDatabaseName("ix_customer_savings_gifts_tenant_branch_date");

        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CustomerSavingsAccount>().WithMany().HasForeignKey(x => x.SavingsAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Sale>().WithMany().HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ProductVariant>().WithMany().HasForeignKey(x => x.ProductVariantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(x => x.RecordedByUserId).OnDelete(DeleteBehavior.Restrict);
    }
}
