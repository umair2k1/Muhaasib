using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class PurchaseExtractionDraftConfiguration : IEntityTypeConfiguration<PurchaseExtractionDraft>
{
    public void Configure(EntityTypeBuilder<PurchaseExtractionDraft> builder)
    {
        builder.ToTable("purchase_extraction_drafts", t =>
        {
            t.HasCheckConstraint(
                "ck_purchase_extraction_drafts_source",
                "extraction_source = 'ON_DEVICE_OCR' AND on_device_processed = true");
            t.HasCheckConstraint(
                "ck_purchase_extraction_drafts_status",
                "status IN ('DRAFT_PENDING_REVIEW','REVIEWED_AWAITING_CONFIRMATION','CONFIRMED_POSTED','REJECTED')");
            t.HasCheckConstraint(
                "ck_purchase_extraction_drafts_counts",
                "line_count >= 0 AND uncertain_line_count >= 0 AND uncertain_line_count <= line_count AND unmatched_line_count >= 0 AND unmatched_line_count <= line_count AND (computed_total_amount IS NULL OR computed_total_amount >= 0)");
            t.HasCheckConstraint(
                "ck_purchase_extraction_drafts_review_evidence",
                "(status = 'DRAFT_PENDING_REVIEW' AND reviewed_payload_json IS NULL AND reviewed_by_user_id IS NULL AND reviewed_at IS NULL AND all_uncertain_lines_resolved = false AND computed_total_amount IS NULL) " +
                "OR (status IN ('REVIEWED_AWAITING_CONFIRMATION','CONFIRMED_POSTED') AND reviewed_payload_json IS NOT NULL AND reviewed_by_user_id IS NOT NULL AND reviewed_at IS NOT NULL AND all_uncertain_lines_resolved = true AND computed_total_amount IS NOT NULL AND line_count >= 1) " +
                "OR (status = 'REJECTED')");
            t.HasCheckConstraint(
                "ck_purchase_extraction_drafts_confirm_evidence",
                "(status = 'CONFIRMED_POSTED' AND confirmed_by_user_id IS NOT NULL AND confirmed_at IS NOT NULL AND posted_purchase_invoice_id IS NOT NULL) " +
                "OR (status <> 'CONFIRMED_POSTED' AND confirmed_by_user_id IS NULL AND confirmed_at IS NULL AND posted_purchase_invoice_id IS NULL)");
            t.HasCheckConstraint(
                "ck_purchase_extraction_drafts_reject_evidence",
                "(status = 'REJECTED' AND rejected_by_user_id IS NOT NULL AND rejected_at IS NOT NULL AND char_length(btrim(COALESCE(rejection_reason, ''))) > 0) " +
                "OR (status <> 'REJECTED' AND rejected_by_user_id IS NULL AND rejected_at IS NULL AND rejection_reason IS NULL)");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.BranchId).HasColumnName("branch_id").IsRequired();
        builder.Property(x => x.SourceAttachmentId).HasColumnName("source_attachment_id").IsRequired();

        builder.Property(x => x.ExtractionSource)
            .HasColumnName("extraction_source")
            .HasMaxLength(PurchaseExtractionDraft.MaxExtractionSourceLength)
            .HasDefaultValue(PurchaseExtractionSource.OnDeviceOcr)
            .IsRequired();

        builder.Property(x => x.ExtractionEngine)
            .HasColumnName("extraction_engine")
            .HasMaxLength(PurchaseExtractionDraft.MaxEngineNameLength)
            .IsRequired();

        builder.Property(x => x.ExtractionEngineVersion)
            .HasColumnName("extraction_engine_version")
            .HasMaxLength(PurchaseExtractionDraft.MaxEngineVersionLength);

        builder.Property(x => x.OnDeviceProcessed)
            .HasColumnName("on_device_processed")
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasMaxLength(PurchaseExtractionDraft.MaxStatusLength)
            .HasDefaultValue(PurchaseExtractionDraftStatus.DraftPendingReview)
            .IsRequired();

        builder.Property(x => x.ExtractedPayloadJson)
            .HasColumnName("extracted_payload_json")
            .HasColumnType("jsonb")
            .IsRequired();

        builder.Property(x => x.ReviewedPayloadJson)
            .HasColumnName("reviewed_payload_json")
            .HasColumnType("jsonb");

        builder.Property(x => x.RawOcrText)
            .HasColumnName("raw_ocr_text")
            .HasMaxLength(PurchaseExtractionDraft.MaxRawOcrTextLength);

        builder.Property(x => x.SupplierInvoiceNo)
            .HasColumnName("supplier_invoice_no")
            .HasMaxLength(PurchaseExtractionDraft.MaxSupplierInvoiceNoLength);

        builder.Property(x => x.SupplierName)
            .HasColumnName("supplier_name")
            .HasMaxLength(PurchaseExtractionDraft.MaxSupplierNameLength);

        builder.Property(x => x.PurchaseDate)
            .HasColumnName("purchase_date");

        builder.Property(x => x.LineCount).HasColumnName("line_count").IsRequired();
        builder.Property(x => x.UncertainLineCount).HasColumnName("uncertain_line_count").IsRequired();
        builder.Property(x => x.UnmatchedLineCount).HasColumnName("unmatched_line_count").IsRequired();
        builder.Property(x => x.HasUncertainMatches).HasColumnName("has_uncertain_matches").IsRequired();
        builder.Property(x => x.AllUncertainLinesResolved).HasColumnName("all_uncertain_lines_resolved").IsRequired();
        builder.Property(x => x.ComputedTotalAmount).HasColumnName("computed_total_amount").HasPrecision(18, 2);

        builder.Property(x => x.CreatedByUserId).HasColumnName("created_by_user_id").IsRequired();
        builder.Property(x => x.CreatedByDeviceId).HasColumnName("created_by_device_id").HasMaxLength(PurchaseExtractionDraft.MaxDeviceIdLength);
        builder.Property(x => x.OperationId).HasColumnName("operation_id").HasMaxLength(PurchaseExtractionDraft.MaxOperationIdLength);
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()").IsRequired();

        builder.Property(x => x.ReviewedByUserId).HasColumnName("reviewed_by_user_id");
        builder.Property(x => x.ReviewedByDeviceId).HasColumnName("reviewed_by_device_id").HasMaxLength(PurchaseExtractionDraft.MaxDeviceIdLength);
        builder.Property(x => x.ReviewedAt).HasColumnName("reviewed_at");

        builder.Property(x => x.ConfirmedByUserId).HasColumnName("confirmed_by_user_id");
        builder.Property(x => x.ConfirmedByDeviceId).HasColumnName("confirmed_by_device_id").HasMaxLength(PurchaseExtractionDraft.MaxDeviceIdLength);
        builder.Property(x => x.ConfirmedAt).HasColumnName("confirmed_at");
        builder.Property(x => x.PostedPurchaseInvoiceId).HasColumnName("posted_purchase_invoice_id");

        builder.Property(x => x.RejectedByUserId).HasColumnName("rejected_by_user_id");
        builder.Property(x => x.RejectedByDeviceId).HasColumnName("rejected_by_device_id").HasMaxLength(PurchaseExtractionDraft.MaxDeviceIdLength);
        builder.Property(x => x.RejectedAt).HasColumnName("rejected_at");
        builder.Property(x => x.RejectionReason).HasColumnName("rejection_reason").HasMaxLength(PurchaseExtractionDraft.MaxRejectionReasonLength);

        builder.Property(x => x.RowVersion).HasColumnName("xmin").IsRowVersion();

        builder.HasIndex(x => new { x.TenantId, x.BranchId, x.Status, x.CreatedAt })
            .HasDatabaseName("ix_purchase_extraction_drafts_tenant_branch_status");

        builder.HasIndex(x => x.SourceAttachmentId)
            .IsUnique()
            .HasDatabaseName("ux_purchase_extraction_drafts_source_attachment_id");

        builder.HasIndex(x => x.PostedPurchaseInvoiceId)
            .IsUnique()
            .HasFilter("posted_purchase_invoice_id IS NOT NULL")
            .HasDatabaseName("ux_purchase_extraction_drafts_posted_invoice_id");

        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(x => x.TenantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(x => x.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<DocumentAttachment>()
            .WithMany()
            .HasForeignKey(x => x.SourceAttachmentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.ReviewedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.ConfirmedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.RejectedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
