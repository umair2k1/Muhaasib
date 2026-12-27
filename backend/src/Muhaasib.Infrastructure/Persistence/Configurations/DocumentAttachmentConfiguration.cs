using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Muhaasib.Domain.Documents;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

public class DocumentAttachmentConfiguration : IEntityTypeConfiguration<DocumentAttachment>
{
    public void Configure(EntityTypeBuilder<DocumentAttachment> builder)
    {
        builder.ToTable("document_attachments", t =>
        {
            t.HasCheckConstraint(
                "ck_document_attachments_owner_type",
                "owner_type IN ('PURCHASE','EXPENSE','SALE_INVOICE','SUPPLIER_RETURN','CREDIT_NOTE','DEBIT_NOTE','DELIVERY_CHALLAN','PAYMENT_RECEIPT','REPORT','PURCHASE_EXTRACTION_DRAFT')");
            t.HasCheckConstraint(
                "ck_document_attachments_document_kind",
                "document_kind IN ('PURCHASE_INVOICE','EXPENSE_RECEIPT','GENERATED_INVOICE_PDF','GENERATED_SUPPLIER_RETURN_PDF','GENERATED_CREDIT_NOTE_PDF','GENERATED_DEBIT_NOTE_PDF','GENERATED_DELIVERY_CHALLAN_PDF','GENERATED_PAYMENT_RECEIPT_PDF','REPORT_ARCHIVE','PURCHASE_EXTRACTION_SOURCE')");
            t.HasCheckConstraint(
                "ck_document_attachments_owner_kind_pair",
                "(owner_type = 'PURCHASE' AND document_kind = 'PURCHASE_INVOICE') " +
                "OR (owner_type = 'EXPENSE' AND document_kind = 'EXPENSE_RECEIPT') " +
                "OR (owner_type = 'SALE_INVOICE' AND document_kind = 'GENERATED_INVOICE_PDF') " +
                "OR (owner_type = 'SUPPLIER_RETURN' AND document_kind = 'GENERATED_SUPPLIER_RETURN_PDF') " +
                "OR (owner_type = 'CREDIT_NOTE' AND document_kind = 'GENERATED_CREDIT_NOTE_PDF') " +
                "OR (owner_type = 'DEBIT_NOTE' AND document_kind = 'GENERATED_DEBIT_NOTE_PDF') " +
                "OR (owner_type = 'DELIVERY_CHALLAN' AND document_kind = 'GENERATED_DELIVERY_CHALLAN_PDF') " +
                "OR (owner_type = 'PAYMENT_RECEIPT' AND document_kind = 'GENERATED_PAYMENT_RECEIPT_PDF') " +
                "OR (owner_type = 'REPORT' AND document_kind = 'REPORT_ARCHIVE') " +
                "OR (owner_type = 'PURCHASE_EXTRACTION_DRAFT' AND document_kind = 'PURCHASE_EXTRACTION_SOURCE')");
            t.HasCheckConstraint(
                "ck_document_attachments_status",
                "status IN ('ACTIVE','REMOVED')");
            t.HasCheckConstraint(
                "ck_document_attachments_size_bytes",
                "size_bytes > 0");
            t.HasCheckConstraint(
                "ck_document_attachments_sha256_len",
                "char_length(plaintext_sha256) = 64 AND char_length(storage_sha256) = 64");
            t.HasCheckConstraint(
                "ck_document_attachments_encryption_tuple",
                "(is_encrypted = true AND encryption_key_version >= 1 AND encryption_envelope_version IS NOT NULL) " +
                "OR (is_encrypted = false AND encryption_key_version IS NULL AND encryption_envelope_version IS NULL)");
            t.HasCheckConstraint(
                "ck_document_attachments_removal_evidence",
                "(status = 'ACTIVE' AND removed_by_user_id IS NULL AND removed_at IS NULL AND removal_reason IS NULL AND replaced_by_attachment_id IS NULL) " +
                "OR (status = 'REMOVED' AND removed_by_user_id IS NOT NULL AND removed_at IS NOT NULL AND removal_reason IS NOT NULL)");
            t.HasCheckConstraint(
                "ck_document_attachments_no_self_replace",
                "replaced_by_attachment_id IS NULL OR replaced_by_attachment_id <> id");
        });

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id");

        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.BranchId).HasColumnName("branch_id");

        builder.Property(x => x.OwnerType)
            .HasColumnName("owner_type")
            .HasMaxLength(DocumentAttachment.MaxOwnerTypeLength)
            .IsRequired();

        builder.Property(x => x.OwnerId)
            .HasColumnName("owner_id")
            .IsRequired();

        builder.Property(x => x.DocumentKind)
            .HasColumnName("document_kind")
            .HasMaxLength(DocumentAttachment.MaxDocumentKindLength)
            .IsRequired();

        builder.Property(x => x.OriginalFileName)
            .HasColumnName("original_file_name")
            .HasMaxLength(DocumentAttachment.MaxFileNameLength)
            .IsRequired();

        builder.Property(x => x.ContentType)
            .HasColumnName("content_type")
            .HasMaxLength(DocumentAttachment.MaxContentTypeLength)
            .IsRequired();

        builder.Property(x => x.SizeBytes)
            .HasColumnName("size_bytes")
            .IsRequired();

        builder.Property(x => x.PlaintextSha256)
            .HasColumnName("plaintext_sha256")
            .HasMaxLength(DocumentAttachment.Sha256HexLength)
            .IsRequired();

        builder.Property(x => x.StorageBucket)
            .HasColumnName("storage_bucket")
            .HasMaxLength(DocumentAttachment.MaxBucketLength)
            .IsRequired();

        builder.Property(x => x.StorageKey)
            .HasColumnName("storage_key")
            .HasMaxLength(DocumentAttachment.MaxStorageKeyLength)
            .IsRequired();

        builder.Property(x => x.StorageSha256)
            .HasColumnName("storage_sha256")
            .HasMaxLength(DocumentAttachment.Sha256HexLength)
            .IsRequired();

        builder.Property(x => x.IsEncrypted)
            .HasColumnName("is_encrypted")
            .IsRequired();

        builder.Property(x => x.EncryptionKeyVersion)
            .HasColumnName("encryption_key_version");

        builder.Property(x => x.EncryptionEnvelopeVersion)
            .HasColumnName("encryption_envelope_version")
            .HasMaxLength(DocumentAttachment.MaxEnvelopeVersionLength);

        builder.Property(x => x.UploadedByUserId)
            .HasColumnName("uploaded_by_user_id")
            .IsRequired();

        builder.Property(x => x.UploadedByDeviceId)
            .HasColumnName("uploaded_by_device_id")
            .HasMaxLength(DocumentAttachment.MaxDeviceIdLength);

        builder.Property(x => x.OperationId)
            .HasColumnName("operation_id")
            .HasMaxLength(DocumentAttachment.MaxOperationIdLength);

        builder.Property(x => x.UploadedAt)
            .HasColumnName("uploaded_at")
            .HasDefaultValueSql("now()")
            .IsRequired();

        builder.Property(x => x.Status)
            .HasColumnName("status")
            .HasMaxLength(DocumentAttachment.MaxStatusLength)
            .HasDefaultValue(DocumentAttachmentStatus.Active)
            .IsRequired();

        builder.Property(x => x.RemovedByUserId)
            .HasColumnName("removed_by_user_id");

        builder.Property(x => x.RemovedByDeviceId)
            .HasColumnName("removed_by_device_id")
            .HasMaxLength(DocumentAttachment.MaxDeviceIdLength);

        builder.Property(x => x.RemovedAt)
            .HasColumnName("removed_at");

        builder.Property(x => x.RemovalReason)
            .HasColumnName("removal_reason")
            .HasMaxLength(DocumentAttachment.MaxRemovalReasonLength);

        builder.Property(x => x.ReplacedByAttachmentId)
            .HasColumnName("replaced_by_attachment_id");

        builder.Property(x => x.RowVersion)
            .IsRowVersion();

        builder.HasIndex(x => new { x.TenantId, x.OwnerType, x.OwnerId, x.UploadedAt })
            .HasDatabaseName("ix_document_attachments_tenant_owner");

        builder.HasIndex(x => new { x.TenantId, x.BranchId })
            .HasDatabaseName("ix_document_attachments_tenant_branch");

        builder.HasIndex(x => new { x.StorageBucket, x.StorageKey })
            .IsUnique()
            .HasDatabaseName("ux_document_attachments_storage_key");

        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(x => x.TenantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Branch>()
            .WithMany()
            .HasForeignKey(x => x.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UploadedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.RemovedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<DocumentAttachment>()
            .WithMany()
            .HasForeignKey(x => x.ReplacedByAttachmentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
