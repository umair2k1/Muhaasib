using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class PurchaseInvoiceConfiguration : IEntityTypeConfiguration<PurchaseInvoice>
{
    public void Configure(EntityTypeBuilder<PurchaseInvoice> builder)
    {
        builder.ToTable("purchase_invoices", t =>
        {
            t.HasCheckConstraint("ck_purchase_invoices_amounts",
                "subtotal >= 0 AND line_discount_total >= 0 AND freight >= 0 AND purchase_discount >= 0 AND non_creditable_tax >= 0 " +
                "AND creditable_tax_total >= 0 AND line_non_creditable_tax_total >= 0 AND non_creditable_tax_total >= 0 " +
                "AND total_tax >= 0 AND total_cgst >= 0 AND total_sgst >= 0 AND total_igst >= 0 " +
                "AND total_landed_cost >= 0 AND total_amount >= 0 AND (printed_bill_total IS NULL OR printed_bill_total >= 0) " +
                "AND amount_paid >= 0 AND outstanding_amount >= 0 AND amount_paid <= total_amount AND outstanding_amount = total_amount - amount_paid");
            t.HasCheckConstraint("ck_purchase_invoices_payment_mode",
                "payment_mode IN ('Cash', 'UPI', 'BankTransfer', 'Cheque', 'Credit')");
            t.HasCheckConstraint("ck_purchase_invoices_payment_mode_consistency",
                "(amount_paid = 0 AND payment_mode = 'Credit') OR (amount_paid > 0 AND payment_mode <> 'Credit')");
            t.HasCheckConstraint("ck_purchase_invoices_document_classification",
                "document_classification IN ('INVOICED', 'UNBILLED')");
            t.HasCheckConstraint("ck_purchase_invoices_invoiced_requires_no",
                "document_classification <> 'INVOICED' OR char_length(btrim(COALESCE(supplier_invoice_no, ''))) > 0");
            t.HasCheckConstraint("ck_purchase_invoices_duplicate_override",
                "(duplicate_override_by_user_id IS NULL AND duplicate_override_at IS NULL AND duplicate_override_reason IS NULL) OR " +
                "(duplicate_override_by_user_id IS NOT NULL AND duplicate_override_at IS NOT NULL AND char_length(btrim(COALESCE(duplicate_override_reason, ''))) > 0)");
            t.HasCheckConstraint("ck_purchase_invoices_extraction_source_pair",
                "(source_extraction_draft_id IS NULL AND source_attachment_id IS NULL) OR " +
                "(source_extraction_draft_id IS NOT NULL AND source_attachment_id IS NOT NULL)");
        });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(x => x.SupplierId).HasColumnName("supplier_id");
        builder.Property(x => x.SupplierName).HasColumnName("supplier_name");
        builder.Property(x => x.SupplierPhone).HasColumnName("supplier_phone");
        builder.Property(x => x.SupplierAddress).HasColumnName("supplier_address");
        builder.Property(x => x.SupplierGstin).HasColumnName("supplier_gstin").HasMaxLength(20);
        builder.Property(x => x.SellerName).HasColumnName("seller_name");
        builder.Property(x => x.SellerPhone).HasColumnName("seller_phone");
        builder.Property(x => x.SellerAddress).HasColumnName("seller_address");
        builder.Property(x => x.SupplierInvoiceNo).HasColumnName("supplier_invoice_no").HasMaxLength(100);
        builder.Property(x => x.NormalizedSupplierInvoiceNo).HasColumnName("normalized_supplier_invoice_no").HasMaxLength(100);
        builder.Property(x => x.FinancialYear).HasColumnName("financial_year").HasMaxLength(10).IsRequired();
        builder.Property(x => x.PurchaseDate).HasColumnName("purchase_date").IsRequired();
        builder.Property(x => x.DocumentClassification)
            .HasColumnName("document_classification")
            .HasMaxLength(32)
            .HasDefaultValue(PurchaseDocumentClassification.Unbilled)
            .IsRequired();
        builder.Property(x => x.PlaceOfSupplyStateCode).HasColumnName("place_of_supply_state_code").HasMaxLength(2);
        builder.Property(x => x.IsInterState).HasColumnName("is_inter_state").HasDefaultValue(false).IsRequired();
        builder.Property(x => x.ImportBatchId).HasColumnName("import_batch_id");

        builder.Property(x => x.Subtotal).HasColumnName("subtotal").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.LineDiscountTotal).HasColumnName("line_discount_total").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.Freight).HasColumnName("freight").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.PurchaseDiscount).HasColumnName("purchase_discount").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.NonCreditableTax).HasColumnName("non_creditable_tax").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.OtherAdjustments).HasColumnName("other_adjustments").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.CreditableTaxTotal).HasColumnName("creditable_tax_total").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.LineNonCreditableTaxTotal).HasColumnName("line_non_creditable_tax_total").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.NonCreditableTaxTotal).HasColumnName("non_creditable_tax_total").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.TotalTax).HasColumnName("total_tax").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.TotalCgst).HasColumnName("total_cgst").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.TotalSgst).HasColumnName("total_sgst").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.TotalIgst).HasColumnName("total_igst").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.TotalLandedCost).HasColumnName("total_landed_cost").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.TotalAmount).HasColumnName("total_amount").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.PrintedBillTotal).HasColumnName("printed_bill_total").HasPrecision(18, 2);
        builder.Property(x => x.RoundOffVariance).HasColumnName("round_off_variance").HasPrecision(18, 2);

        builder.Property(x => x.AmountPaid).HasColumnName("amount_paid").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.OutstandingAmount).HasColumnName("outstanding_amount").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(x => x.PaymentMode)
            .HasColumnName("payment_mode")
            .HasMaxLength(32)
            .HasDefaultValue(SupplierPaymentMode.Credit)
            .IsRequired();
        builder.Property(x => x.PaymentAccountId).HasColumnName("payment_account_id");
        builder.Property(x => x.SupplierPaymentApprovalRequestId).HasColumnName("supplier_payment_approval_request_id");

        builder.Property(x => x.ReclassifiedByUserId).HasColumnName("reclassified_by_user_id");
        builder.Property(x => x.ReclassifiedAt).HasColumnName("reclassified_at");
        builder.Property(x => x.ReclassificationReason).HasColumnName("reclassification_reason").HasMaxLength(500);

        builder.Property(x => x.DuplicateOverrideByUserId).HasColumnName("duplicate_override_by_user_id");
        builder.Property(x => x.DuplicateOverrideAt).HasColumnName("duplicate_override_at");
        builder.Property(x => x.DuplicateOverrideReason).HasColumnName("duplicate_override_reason").HasMaxLength(500);

        builder.Property(x => x.SourceExtractionDraftId).HasColumnName("source_extraction_draft_id");
        builder.Property(x => x.SourceAttachmentId).HasColumnName("source_attachment_id");

        builder.Property(x => x.CreatedBy).HasColumnName("created_by").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(x => x.DeviceId).HasColumnName("device_id").HasMaxLength(128);
        builder.Property(x => x.OperationId).HasColumnName("operation_id").HasMaxLength(128);
        builder.Property(x => x.RowVersion).HasColumnName("xmin").IsRowVersion();

        builder.HasIndex(x => new { x.TenantId, x.BranchId, x.PurchaseDate })
            .HasDatabaseName("ix_purchase_invoices_tenant_branch_date");

        builder.HasIndex(x => new { x.TenantId, x.SupplierId, x.PurchaseDate })
            .HasDatabaseName("ix_purchase_invoices_tenant_supplier_date");

        builder.HasIndex(x => new { x.TenantId, x.DocumentClassification, x.PurchaseDate })
            .HasDatabaseName("ix_purchase_invoices_tenant_doc_class_date");

        builder.HasIndex(x => new { x.TenantId, x.SupplierId, x.NormalizedSupplierInvoiceNo, x.FinancialYear })
            .HasDatabaseName("ix_purchase_invoices_duplicate_lookup");

        builder.HasIndex(x => new { x.TenantId, x.SupplierId, x.NormalizedSupplierInvoiceNo, x.FinancialYear })
            .IsUnique()
            .HasFilter("supplier_id IS NOT NULL AND document_classification = 'INVOICED' AND normalized_supplier_invoice_no IS NOT NULL AND duplicate_override_by_user_id IS NULL AND import_batch_id IS NULL")
            .HasDatabaseName("ux_purchase_invoices_supplier_invoice_fy");

        builder.HasIndex(x => x.SupplierPaymentApprovalRequestId)
            .IsUnique()
            .HasFilter("supplier_payment_approval_request_id IS NOT NULL")
            .HasDatabaseName("ux_purchase_invoices_supplier_payment_approval_request_id");

        builder.HasIndex(x => x.SourceExtractionDraftId)
            .IsUnique()
            .HasFilter("source_extraction_draft_id IS NOT NULL")
            .HasDatabaseName("ux_purchase_invoices_source_extraction_draft_id");

        builder.HasOne<PurchaseExtractionDraft>()
            .WithMany()
            .HasForeignKey(x => x.SourceExtractionDraftId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<DocumentAttachment>()
            .WithMany()
            .HasForeignKey(x => x.SourceAttachmentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(x => x.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Supplier>()
            .WithMany()
            .HasForeignKey(x => x.SupplierId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.ReclassifiedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.DuplicateOverrideByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApprovalRequest>()
            .WithMany()
            .HasForeignKey(x => x.SupplierPaymentApprovalRequestId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(x => x.Lines)
            .WithOne()
            .HasForeignKey(p => p.PurchaseInvoiceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
