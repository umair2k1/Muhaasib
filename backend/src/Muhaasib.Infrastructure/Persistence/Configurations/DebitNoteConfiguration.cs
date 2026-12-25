using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class DebitNoteConfiguration : IEntityTypeConfiguration<DebitNote>
{
    public void Configure(EntityTypeBuilder<DebitNote> builder)
    {
        builder.ToTable("debit_notes", t =>
        {
            t.HasCheckConstraint("ck_debit_notes_amounts",
                "total_qty > 0 AND total_taxable >= 0 AND total_cgst >= 0 AND total_sgst >= 0 AND total_igst >= 0 AND grand_total > 0");
            t.HasCheckConstraint("ck_debit_notes_settlement_type",
                "settlement_type IN ('PayableDeduction', 'CashRefund', 'PendingCredit')");
        });

        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).HasColumnName("id");
        builder.Property(d => d.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(d => d.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(d => d.DebitNoteNumber).HasColumnName("debit_note_number").HasMaxLength(32).IsRequired();
        builder.Property(d => d.DebitNoteDate).HasColumnName("debit_note_date").IsRequired();
        builder.Property(d => d.SupplierReturnId).HasColumnName("supplier_return_id").IsRequired();
        builder.Property(d => d.PurchaseId).HasColumnName("purchase_id");
        builder.Property(d => d.SupplierInvoiceNumber).HasColumnName("supplier_invoice_number").HasMaxLength(100);
        builder.Property(d => d.SupplierId).HasColumnName("supplier_id").IsRequired();
        builder.Property(d => d.SupplierName).HasColumnName("supplier_name").HasMaxLength(200).IsRequired();
        builder.Property(d => d.SupplierGstin).HasColumnName("supplier_gstin").HasMaxLength(20);
        builder.Property(d => d.SupplierPhone).HasColumnName("supplier_phone");
        builder.Property(d => d.SupplierAddress).HasColumnName("supplier_address");
        builder.Property(d => d.PlaceOfSupplyStateCode).HasColumnName("place_of_supply_state_code").HasMaxLength(2);
        builder.Property(d => d.IsInterState).HasColumnName("is_inter_state").HasDefaultValue(false).IsRequired();
        builder.Property(d => d.SettlementType).HasColumnName("settlement_type").HasMaxLength(32).IsRequired();
        builder.Property(d => d.Reason).HasColumnName("reason").HasMaxLength(500);
        builder.Property(d => d.Notes).HasColumnName("notes").HasMaxLength(1000);
        builder.Property(d => d.TotalQty).HasColumnName("total_qty").HasPrecision(18, 3).IsRequired();
        builder.Property(d => d.TotalTaxable).HasColumnName("total_taxable").HasPrecision(18, 2).IsRequired();
        builder.Property(d => d.TotalCgst).HasColumnName("total_cgst").HasPrecision(18, 2).IsRequired();
        builder.Property(d => d.TotalSgst).HasColumnName("total_sgst").HasPrecision(18, 2).IsRequired();
        builder.Property(d => d.TotalIgst).HasColumnName("total_igst").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(d => d.GrandTotal).HasColumnName("grand_total").HasPrecision(18, 2).IsRequired();
        builder.Property(d => d.CreatedBy).HasColumnName("created_by").IsRequired();
        builder.Property(d => d.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();
        builder.Property(d => d.DeviceId).HasColumnName("device_id").HasMaxLength(128);
        builder.Property(d => d.OperationId).HasColumnName("operation_id").HasMaxLength(128);

        builder.HasIndex(d => new { d.TenantId, d.DebitNoteNumber })
            .IsUnique()
            .HasDatabaseName("uq_debit_notes_tenant_number");
        builder.HasIndex(d => new { d.TenantId, d.SupplierReturnId })
            .IsUnique()
            .HasDatabaseName("uq_debit_notes_tenant_supplier_return");
        builder.HasIndex(d => new { d.TenantId, d.BranchId, d.DebitNoteDate })
            .HasDatabaseName("ix_debit_notes_tenant_branch_date");

        builder.HasOne<Branch>().WithMany().HasForeignKey(d => d.BranchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SupplierReturn>().WithMany().HasForeignKey(d => d.SupplierReturnId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Purchase>().WithMany().HasForeignKey(d => d.PurchaseId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Supplier>().WithMany().HasForeignKey(d => d.SupplierId).OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(d => d.Items)
            .WithOne()
            .HasForeignKey(i => i.DebitNoteId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(d => d.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public class DebitNoteItemConfiguration : IEntityTypeConfiguration<DebitNoteItem>
{
    public void Configure(EntityTypeBuilder<DebitNoteItem> builder)
    {
        builder.ToTable("debit_note_items", t =>
        {
            t.HasCheckConstraint("ck_debit_note_items_qty_amounts",
                "qty > 0 AND return_rate >= 0 AND gst_rate >= 0 AND taxable >= 0 AND cgst >= 0 AND sgst >= 0 AND igst >= 0 AND line_total >= 0");
        });

        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).HasColumnName("id");
        builder.Property(i => i.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(i => i.DebitNoteId).HasColumnName("debit_note_id").IsRequired();
        builder.Property(i => i.SupplierReturnItemId).HasColumnName("supplier_return_item_id").IsRequired();
        builder.Property(i => i.ProductId).HasColumnName("product_id");
        builder.Property(i => i.ItemName).HasColumnName("item_name").HasMaxLength(200).IsRequired();
        builder.Property(i => i.HsnSnapshot).HasColumnName("hsn_snapshot").HasMaxLength(32);
        builder.Property(i => i.GstRate).HasColumnName("gst_rate").HasPrecision(5, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(i => i.Qty).HasColumnName("qty").HasPrecision(18, 3).IsRequired();
        builder.Property(i => i.ReturnRate).HasColumnName("return_rate").HasPrecision(18, 2).IsRequired();
        builder.Property(i => i.Taxable).HasColumnName("taxable").HasPrecision(18, 2).IsRequired();
        builder.Property(i => i.Cgst).HasColumnName("cgst").HasPrecision(18, 2).IsRequired();
        builder.Property(i => i.Sgst).HasColumnName("sgst").HasPrecision(18, 2).IsRequired();
        builder.Property(i => i.Igst).HasColumnName("igst").HasPrecision(18, 2).HasDefaultValue(0m).IsRequired();
        builder.Property(i => i.LineTotal).HasColumnName("line_total").HasPrecision(18, 2).IsRequired();
        builder.Property(i => i.ImeiNumbers).HasColumnName("imei_numbers").HasColumnType("text[]");

        builder.HasIndex(i => new { i.TenantId, i.DebitNoteId }).HasDatabaseName("ix_debit_note_items_dn");
        builder.HasOne<Product>().WithMany().HasForeignKey(i => i.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}
