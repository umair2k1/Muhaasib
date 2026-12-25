using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class CreditNoteConfiguration : IEntityTypeConfiguration<CreditNote>
{
    public void Configure(EntityTypeBuilder<CreditNote> builder)
    {
        builder.ToTable("credit_notes", t =>
        {
            t.HasCheckConstraint("ck_credit_notes_amounts",
                "total_taxable >= 0 AND total_cgst >= 0 AND total_sgst >= 0 AND total_igst >= 0 AND grand_total > 0");
            t.HasCheckConstraint("ck_credit_notes_no_bill_rules",
                "(is_no_bill_return = false AND original_sale_id IS NOT NULL) OR " +
                "(is_no_bill_return = true AND original_sale_id IS NULL AND no_bill_approval_request_id IS NOT NULL AND char_length(btrim(COALESCE(evidence_notes, ''))) > 0)");
        });

        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).HasColumnName("id");
        builder.Property(c => c.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(c => c.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(c => c.CreditNoteNumber).HasColumnName("credit_note_number").HasMaxLength(32).IsRequired();
        builder.Property(c => c.CreditNoteDate).HasColumnName("credit_note_date").IsRequired();
        builder.Property(c => c.OriginalSaleId).HasColumnName("original_sale_id");
        builder.Property(c => c.OriginalInvoiceNumber).HasColumnName("original_invoice_number").HasMaxLength(32);
        builder.Property(c => c.SaleExchangeId).HasColumnName("sale_exchange_id");
        builder.Property(c => c.CustomerId).HasColumnName("customer_id");
        builder.Property(c => c.CustomerName).HasColumnName("customer_name").HasMaxLength(200).IsRequired();
        builder.Property(c => c.CustomerGstin).HasColumnName("customer_gstin").HasMaxLength(20);
        builder.Property(c => c.PlaceOfSupplyStateCode).HasColumnName("place_of_supply_state_code").HasMaxLength(2);
        builder.Property(c => c.IsInterState).HasColumnName("is_inter_state").HasDefaultValue(false).IsRequired();
        builder.Property(c => c.IsNoBillReturn).HasColumnName("is_no_bill_return").HasDefaultValue(false).IsRequired();
        builder.Property(c => c.NoBillApprovalRequestId).HasColumnName("no_bill_approval_request_id");
        builder.Property(c => c.EvidenceNotes).HasColumnName("evidence_notes").HasMaxLength(CreditNote.MaxEvidenceLength);
        builder.Property(c => c.Reason).HasColumnName("reason").HasMaxLength(CreditNote.MaxReasonLength).IsRequired();
        builder.Property(c => c.TotalTaxable).HasColumnName("total_taxable").HasPrecision(18, 2).IsRequired();
        builder.Property(c => c.TotalCgst).HasColumnName("total_cgst").HasPrecision(18, 2).IsRequired();
        builder.Property(c => c.TotalSgst).HasColumnName("total_sgst").HasPrecision(18, 2).IsRequired();
        builder.Property(c => c.TotalIgst).HasColumnName("total_igst").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(c => c.GrandTotal).HasColumnName("grand_total").HasPrecision(18, 2).IsRequired();
        builder.Property(c => c.CreatedBy).HasColumnName("created_by").IsRequired();
        builder.Property(c => c.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(c => c.DeviceId).HasColumnName("device_id").HasMaxLength(128);
        builder.Property(c => c.OperationId).HasColumnName("operation_id").HasMaxLength(128);

        builder.HasIndex(c => new { c.TenantId, c.CreditNoteNumber })
            .IsUnique()
            .HasDatabaseName("uq_credit_notes_tenant_number");
        builder.HasIndex(c => new { c.TenantId, c.BranchId, c.CreditNoteDate })
            .HasDatabaseName("ix_credit_notes_tenant_branch_date");
        builder.HasIndex(c => new { c.TenantId, c.OriginalSaleId })
            .HasFilter("original_sale_id IS NOT NULL")
            .HasDatabaseName("ix_credit_notes_tenant_original_sale");
        builder.HasIndex(c => new { c.TenantId, c.NoBillApprovalRequestId })
            .IsUnique()
            .HasFilter("no_bill_approval_request_id IS NOT NULL")
            .HasDatabaseName("ix_credit_notes_tenant_approval");

        builder.HasOne<Branch>().WithMany().HasForeignKey(c => c.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Sale>().WithMany().HasForeignKey(c => c.OriginalSaleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SaleExchange>().WithMany().HasForeignKey(c => c.SaleExchangeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Customer>().WithMany().HasForeignKey(c => c.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApprovalRequest>().WithMany().HasForeignKey(c => c.NoBillApprovalRequestId).OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(c => c.Items)
            .WithOne()
            .HasForeignKey(i => i.CreditNoteId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(c => c.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public class CreditNoteItemConfiguration : IEntityTypeConfiguration<CreditNoteItem>
{
    public void Configure(EntityTypeBuilder<CreditNoteItem> builder)
    {
        builder.ToTable("credit_note_items", t =>
        {
            t.HasCheckConstraint("ck_credit_note_items_qty_amounts",
                "qty > 0 AND unit_price >= 0 AND gst_rate >= 0 AND taxable >= 0 AND cgst >= 0 AND sgst >= 0 AND igst >= 0 AND line_total >= 0");
        });

        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).HasColumnName("id");
        builder.Property(i => i.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(i => i.CreditNoteId).HasColumnName("credit_note_id").IsRequired();
        builder.Property(i => i.OriginalSaleItemId).HasColumnName("original_sale_item_id");
        builder.Property(i => i.ProductId).HasColumnName("product_id");
        builder.Property(i => i.ProductVariantId).HasColumnName("product_variant_id");
        builder.Property(i => i.ItemName).HasColumnName("item_name").HasMaxLength(200).IsRequired();
        builder.Property(i => i.Category).HasColumnName("category").HasMaxLength(100).IsRequired();
        builder.Property(i => i.HsnSnapshot).HasColumnName("hsn_snapshot").HasMaxLength(32);
        builder.Property(i => i.GstRate).HasColumnName("gst_rate").HasPrecision(5, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(i => i.Qty).HasColumnName("qty").HasPrecision(18, 3).IsRequired();
        builder.Property(i => i.UnitPrice).HasColumnName("unit_price").HasPrecision(18, 2).IsRequired();
        builder.Property(i => i.Taxable).HasColumnName("taxable").HasPrecision(18, 2).IsRequired();
        builder.Property(i => i.Cgst).HasColumnName("cgst").HasPrecision(18, 2).IsRequired();
        builder.Property(i => i.Sgst).HasColumnName("sgst").HasPrecision(18, 2).IsRequired();
        builder.Property(i => i.Igst).HasColumnName("igst").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(i => i.LineTotal).HasColumnName("line_total").HasPrecision(18, 2).IsRequired();
        builder.Property(i => i.IsDamaged).HasColumnName("is_damaged").HasDefaultValue(false).IsRequired();
        builder.Property(i => i.Imei).HasColumnName("imei");

        builder.HasIndex(i => new { i.TenantId, i.CreditNoteId }).HasDatabaseName("ix_credit_note_items_cn");
        builder.HasOne<Product>().WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}
