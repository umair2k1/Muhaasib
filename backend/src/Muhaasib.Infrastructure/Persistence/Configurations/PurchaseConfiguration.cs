using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class PurchaseConfiguration : IEntityTypeConfiguration<Purchase>
{
    public void Configure(EntityTypeBuilder<Purchase> builder)
    {
        builder.ToTable("purchases", t =>
        {
            t.HasCheckConstraint("ck_purchases_payment_amounts",
                "total_amount >= 0 AND amount_paid >= 0 AND outstanding_amount >= 0 AND amount_paid <= total_amount AND outstanding_amount = total_amount - amount_paid");
            t.HasCheckConstraint("ck_purchases_payment_mode",
                "payment_mode IN ('Cash', 'UPI', 'BankTransfer', 'Cheque', 'Credit')");
            t.HasCheckConstraint("ck_purchases_payment_mode_consistency",
                "(amount_paid = 0 AND payment_mode = 'Credit') OR (amount_paid > 0 AND payment_mode <> 'Credit')");
        });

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

        builder.Property(x => x.Qty)
            .HasColumnName("qty")
            .IsRequired();

        builder.Property(x => x.PurchaseRate)
            .HasColumnName("purchase_rate")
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
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.RecognizedUnitCost)
            .HasColumnName("recognized_unit_cost")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.TotalAmount)
            .HasColumnName("total_amount")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.AmountPaid)
            .HasColumnName("amount_paid")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.OutstandingAmount)
            .HasColumnName("outstanding_amount")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.PaymentMode)
            .HasColumnName("payment_mode")
            .HasMaxLength(32)
            .HasDefaultValue(Muhaasib.Domain.Suppliers.SupplierPaymentMode.Credit)
            .IsRequired();

        builder.Property(x => x.PaymentAccountId)
            .HasColumnName("payment_account_id");

        builder.Property(x => x.SupplierId)
            .HasColumnName("supplier_id");

        builder.Property(x => x.SupplierName)
            .HasColumnName("supplier_name");

        builder.Property(x => x.SupplierPhone)
            .HasColumnName("supplier_phone");

        builder.Property(x => x.SupplierAddress)
            .HasColumnName("supplier_address");

        builder.Property(x => x.SellerName)
            .HasColumnName("seller_name");

        builder.Property(x => x.SellerPhone)
            .HasColumnName("seller_phone");

        builder.Property(x => x.SellerAddress)
            .HasColumnName("seller_address");

        builder.Property(x => x.SupplierInvoiceNo)
            .HasColumnName("supplier_invoice_no");

        builder.Property(x => x.ImportBatchId)
            .HasColumnName("import_batch_id");

        builder.Property(x => x.PurchaseDate)
            .HasColumnName("purchase_date")
            .IsRequired();

        builder.Property(x => x.CreatedBy)
            .HasColumnName("created_by")
            .IsRequired();

        builder.Property(x => x.CreatedAt)
            .HasColumnName("created_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Property(x => x.DeviceId)
            .HasColumnName("device_id")
            .HasMaxLength(128);

        builder.Property(x => x.OperationId)
            .HasColumnName("operation_id")
            .HasMaxLength(128);

        builder.HasIndex(x => new { x.TenantId, x.BranchId, x.ProductId })
            .HasDatabaseName("ix_purchases_tenant_branch_product");

        builder.HasIndex(x => new { x.TenantId, x.BranchId, x.PurchaseDate })
            .HasDatabaseName("ix_purchases_tenant_branch_date");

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
    }
}
