using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Identity;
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
            t.HasCheckConstraint("ck_purchases_document_classification",
                "document_classification IN ('INVOICED', 'UNBILLED')");
            t.HasCheckConstraint("ck_purchases_line_amounts",
                "line_discount >= 0 AND line_subtotal >= 0 AND gst_rate >= 0 AND gst_rate <= 100 AND cgst >= 0 AND sgst >= 0 AND igst >= 0 AND creditable_tax >= 0 AND line_non_creditable_tax >= 0 AND allocated_non_creditable_tax >= 0");
            t.HasCheckConstraint("ck_purchases_line_number", "line_number >= 1");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .HasColumnName("id");

        builder.Property(x => x.PurchaseInvoiceId)
            .HasColumnName("purchase_invoice_id")
            .IsRequired();

        builder.Property(x => x.LineNumber)
            .HasColumnName("line_number")
            .HasDefaultValue(1)
            .IsRequired();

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
            .HasPrecision(18, 3)
            .IsRequired();

        builder.Property(x => x.PurchaseRate)
            .HasColumnName("purchase_rate")
            .HasPrecision(18, 2)
            .IsRequired();

        builder.Property(x => x.LineDiscount)
            .HasColumnName("line_discount")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.LineSubtotal)
            .HasColumnName("line_subtotal")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.HsnCode)
            .HasColumnName("hsn_code")
            .HasMaxLength(32);

        builder.Property(x => x.GstRate)
            .HasColumnName("gst_rate")
            .HasPrecision(5, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.IsTaxCreditable)
            .HasColumnName("is_tax_creditable")
            .HasDefaultValue(true)
            .IsRequired();

        builder.Property(x => x.Cgst)
            .HasColumnName("cgst")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.Sgst)
            .HasColumnName("sgst")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.Igst)
            .HasColumnName("igst")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.CreditableTax)
            .HasColumnName("creditable_tax")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.LineNonCreditableTax)
            .HasColumnName("line_non_creditable_tax")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();

        builder.Property(x => x.AllocatedNonCreditableTax)
            .HasColumnName("allocated_non_creditable_tax")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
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

        builder.Property(x => x.DocumentClassification)
            .HasColumnName("document_classification")
            .HasMaxLength(32)
            .HasDefaultValue(PurchaseDocumentClassification.Unbilled)
            .IsRequired();

        builder.Property(x => x.ReclassifiedByUserId)
            .HasColumnName("reclassified_by_user_id");

        builder.Property(x => x.ReclassifiedAt)
            .HasColumnName("reclassified_at");

        builder.Property(x => x.ReclassificationReason)
            .HasColumnName("reclassification_reason")
            .HasMaxLength(500);

        builder.Property(x => x.SupplierPaymentApprovalRequestId)
            .HasColumnName("supplier_payment_approval_request_id");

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

        builder.Property(x => x.RowVersion)
            .HasColumnName("xmin")
            .IsRowVersion();

        builder.HasIndex(x => new { x.TenantId, x.PurchaseInvoiceId, x.LineNumber })
            .HasDatabaseName("ix_purchases_tenant_invoice_line");

        builder.HasIndex(x => new { x.TenantId, x.BranchId, x.ProductId })
            .HasDatabaseName("ix_purchases_tenant_branch_product");

        builder.HasIndex(x => new { x.TenantId, x.BranchId, x.PurchaseDate })
            .HasDatabaseName("ix_purchases_tenant_branch_date");

        builder.HasIndex(x => new { x.TenantId, x.DocumentClassification, x.PurchaseDate })
            .HasDatabaseName("ix_purchases_tenant_doc_class_date");

        builder.HasIndex(x => x.SupplierPaymentApprovalRequestId)
            .IsUnique()
            .HasFilter("supplier_payment_approval_request_id IS NOT NULL")
            .HasDatabaseName("ux_purchases_supplier_payment_approval_request_id");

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

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.ReclassifiedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApprovalRequest>()
            .WithMany()
            .HasForeignKey(x => x.SupplierPaymentApprovalRequestId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
