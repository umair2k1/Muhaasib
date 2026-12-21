using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Documents;

/// <summary>
/// Immutable, audited document attachment metadata linking business records
/// (purchases, expenses, archived invoices, return notes, reports) to S3-compatible object storage (§9.4, §11.1, §16.1, §19).
/// Rows are never hard-deleted; owner-restricted removal/replacement records a soft tombstone preserving audit history.
/// </summary>
public class DocumentAttachment
{
    public const int MaxOwnerTypeLength = 32;
    public const int MaxDocumentKindLength = 40;
    public const int MaxStatusLength = 16;
    public const int MaxFileNameLength = 200;
    public const int MaxContentTypeLength = 100;
    public const int MaxBucketLength = 128;
    public const int MaxStorageKeyLength = 512;
    public const int MaxEnvelopeVersionLength = 32;
    public const int MaxDeviceIdLength = 128;
    public const int MaxOperationIdLength = 128;
    public const int MaxRemovalReasonLength = 500;
    public const int Sha256HexLength = 64;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid? BranchId { get; private set; }
    public string OwnerType { get; private set; } = default!;
    public Guid OwnerId { get; private set; }
    public string DocumentKind { get; private set; } = default!;
    public string OriginalFileName { get; private set; } = default!;
    public string ContentType { get; private set; } = default!;
    public long SizeBytes { get; private set; }
    public string PlaintextSha256 { get; private set; } = default!;
    public string StorageBucket { get; private set; } = default!;
    public string StorageKey { get; private set; } = default!;
    public string StorageSha256 { get; private set; } = default!;
    public bool IsEncrypted { get; private set; }
    public int? EncryptionKeyVersion { get; private set; }
    public string? EncryptionEnvelopeVersion { get; private set; }
    public Guid UploadedByUserId { get; private set; }
    public string? UploadedByDeviceId { get; private set; }
    public string? OperationId { get; private set; }
    public DateTimeOffset UploadedAt { get; private set; }
    public string Status { get; private set; } = DocumentAttachmentStatus.Active;
    public Guid? RemovedByUserId { get; private set; }
    public string? RemovedByDeviceId { get; private set; }
    public DateTimeOffset? RemovedAt { get; private set; }
    public string? RemovalReason { get; private set; }
    public Guid? ReplacedByAttachmentId { get; private set; }
    public uint RowVersion { get; private set; }

    private DocumentAttachment() { }

    public static DocumentAttachment Create(
        Guid id,
        Guid tenantId,
        Guid? branchId,
        string ownerType,
        Guid ownerId,
        string documentKind,
        string originalFileName,
        string contentType,
        long sizeBytes,
        string plaintextSha256,
        string storageBucket,
        string storageKey,
        string storageSha256,
        bool isEncrypted,
        int? encryptionKeyVersion,
        string? encryptionEnvelopeVersion,
        Guid uploadedByUserId,
        string? uploadedByDeviceId,
        string? operationId,
        DateTimeOffset uploadedAt)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Attachment Id is required.", nameof(id));
        if (tenantId == Guid.Empty)
            throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (ownerId == Guid.Empty)
            throw new DomainValidationException("attachment_invalid_owner", "OwnerId is required.");
        if (uploadedByUserId == Guid.Empty)
            throw new ArgumentException("UploadedByUserId is required.", nameof(uploadedByUserId));
        if (!DocumentOwnerType.TryNormalize(ownerType, out var canonicalOwnerType))
            throw new DomainValidationException("attachment_invalid_owner_type", $"Invalid document owner type '{ownerType}'.");
        if (!Documents.DocumentKind.TryNormalize(documentKind, out var canonicalKind)
            || !Documents.DocumentKind.IsValidForOwner(canonicalOwnerType, canonicalKind))
        {
            throw new DomainValidationException("attachment_invalid_kind", $"Document kind '{documentKind}' is invalid for owner type '{canonicalOwnerType}'.");
        }
        if (sizeBytes <= 0)
            throw new DomainValidationException("attachment_empty", "Attachment file size must be greater than zero.");

        var normalizedContentType = NormalizeContentType(contentType);
        var sanitizedFileName = DocumentFileValidator.SanitizeFileName(originalFileName, normalizedContentType);
        var normalizedPlainHash = NormalizeSha256(plaintextSha256, "PlaintextSha256");
        var normalizedStorageHash = NormalizeSha256(storageSha256, "StorageSha256");
        var normalizedBucket = NormalizeRequired(storageBucket, MaxBucketLength, "StorageBucket");
        var normalizedKey = NormalizeRequired(storageKey, MaxStorageKeyLength, "StorageKey");
        ValidateEncryptionTuple(isEncrypted, encryptionKeyVersion, encryptionEnvelopeVersion, out var normEnvVersion);

        return new DocumentAttachment
        {
            Id = id,
            TenantId = tenantId,
            BranchId = branchId,
            OwnerType = canonicalOwnerType,
            OwnerId = ownerId,
            DocumentKind = canonicalKind,
            OriginalFileName = sanitizedFileName,
            ContentType = normalizedContentType,
            SizeBytes = sizeBytes,
            PlaintextSha256 = normalizedPlainHash,
            StorageBucket = normalizedBucket,
            StorageKey = normalizedKey,
            StorageSha256 = normalizedStorageHash,
            IsEncrypted = isEncrypted,
            EncryptionKeyVersion = isEncrypted ? encryptionKeyVersion : null,
            EncryptionEnvelopeVersion = isEncrypted ? normEnvVersion : null,
            UploadedByUserId = uploadedByUserId,
            UploadedByDeviceId = NormalizeOptional(uploadedByDeviceId, MaxDeviceIdLength),
            OperationId = NormalizeOptional(operationId, MaxOperationIdLength),
            UploadedAt = uploadedAt,
            Status = DocumentAttachmentStatus.Active
        };
    }

    public static DocumentAttachment Rehydrate(
        Guid id,
        Guid tenantId,
        Guid? branchId,
        string ownerType,
        Guid ownerId,
        string documentKind,
        string originalFileName,
        string contentType,
        long sizeBytes,
        string plaintextSha256,
        string storageBucket,
        string storageKey,
        string storageSha256,
        bool isEncrypted,
        int? encryptionKeyVersion,
        string? encryptionEnvelopeVersion,
        Guid uploadedByUserId,
        string? uploadedByDeviceId,
        string? operationId,
        DateTimeOffset uploadedAt,
        string status,
        Guid? removedByUserId,
        string? removedByDeviceId,
        DateTimeOffset? removedAt,
        string? removalReason,
        Guid? replacedByAttachmentId)
    {
        if (!DocumentAttachmentStatus.TryNormalize(status, out var canonicalStatus))
            throw new DomainValidationException("invalid_attachment_record", $"Invalid document attachment status '{status}'.");

        var entity = Create(
            id, tenantId, branchId, ownerType, ownerId, documentKind, originalFileName,
            contentType, sizeBytes, plaintextSha256, storageBucket, storageKey, storageSha256,
            isEncrypted, encryptionKeyVersion, encryptionEnvelopeVersion, uploadedByUserId,
            uploadedByDeviceId, operationId, uploadedAt);

        if (canonicalStatus == DocumentAttachmentStatus.Active)
        {
            if (removedByUserId.HasValue || removedAt.HasValue || !string.IsNullOrWhiteSpace(removalReason) || replacedByAttachmentId.HasValue)
            {
                throw new DomainValidationException("invalid_attachment_record", "Active document attachments cannot carry removal evidence.");
            }
            return entity;
        }

        if (!removedByUserId.HasValue || removedByUserId.Value == Guid.Empty || !removedAt.HasValue || string.IsNullOrWhiteSpace(removalReason))
        {
            throw new DomainValidationException("invalid_attachment_record", "Removed document attachments must carry actor, timestamp, and reason.");
        }

        if (replacedByAttachmentId == id)
        {
            throw new DomainValidationException("invalid_attachment_record", "An attachment cannot reference itself as its replacement.");
        }

        entity.Status = DocumentAttachmentStatus.Removed;
        entity.RemovedByUserId = removedByUserId;
        entity.RemovedByDeviceId = NormalizeOptional(removedByDeviceId, MaxDeviceIdLength);
        entity.RemovedAt = removedAt;
        entity.RemovalReason = NormalizeRequired(removalReason, MaxRemovalReasonLength, "RemovalReason");
        entity.ReplacedByAttachmentId = replacedByAttachmentId;
        return entity;
    }

    public void MarkRemoved(
        Guid actorUserId,
        string? actorDeviceId,
        DateTimeOffset removedAt,
        string reason,
        Guid? replacedByAttachmentId = null)
    {
        if (actorUserId == Guid.Empty)
            throw new ArgumentException("ActorUserId is required.", nameof(actorUserId));
        if (Status == DocumentAttachmentStatus.Removed)
            throw new DomainValidationException("attachment_already_removed", "This document attachment has already been removed.");
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainValidationException("attachment_removal_reason_required", "A reason is required to remove or replace an attachment.");
        if (replacedByAttachmentId.HasValue && (replacedByAttachmentId.Value == Guid.Empty || replacedByAttachmentId.Value == Id))
            throw new DomainValidationException("invalid_attachment_record", "Replacement attachment reference is invalid.");

        Status = DocumentAttachmentStatus.Removed;
        RemovedByUserId = actorUserId;
        RemovedByDeviceId = NormalizeOptional(actorDeviceId, MaxDeviceIdLength);
        RemovedAt = removedAt;
        RemovalReason = NormalizeRequired(reason, MaxRemovalReasonLength, "RemovalReason");
        ReplacedByAttachmentId = replacedByAttachmentId;
    }

    private static string NormalizeContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType) || !DocumentFileValidator.IsAllowedContentType(contentType))
            throw new DomainValidationException("attachment_invalid_type", $"Unsupported document content type '{contentType}'. Allowed: JPEG, PNG, WebP, PDF.");

        return contentType.Trim().ToLowerInvariant();
    }

    private static string NormalizeSha256(string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new DomainValidationException("invalid_attachment_record", $"{field} is required.");

        var normalized = value.Trim().ToLowerInvariant();
        if (normalized.Length != Sha256HexLength || !normalized.All(Uri.IsHexDigit))
            throw new DomainValidationException("invalid_attachment_record", $"{field} must be a 64-character hexadecimal SHA-256 digest.");

        return normalized;
    }

    private static void ValidateEncryptionTuple(
        bool isEncrypted,
        int? keyVersion,
        string? envelopeVersion,
        out string? normalizedEnvelopeVersion)
    {
        if (isEncrypted)
        {
            if (!keyVersion.HasValue || keyVersion.Value < 1 || string.IsNullOrWhiteSpace(envelopeVersion))
                throw new DomainValidationException("invalid_attachment_record", "Encrypted attachments require encryption key version and envelope version.");

            normalizedEnvelopeVersion = NormalizeRequired(envelopeVersion, MaxEnvelopeVersionLength, "EncryptionEnvelopeVersion");
            return;
        }

        if (keyVersion.HasValue || !string.IsNullOrWhiteSpace(envelopeVersion))
            throw new DomainValidationException("invalid_attachment_record", "Unencrypted attachments cannot carry encryption metadata.");

        normalizedEnvelopeVersion = null;
    }

    private static string NormalizeRequired(string? value, int maxLength, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new DomainValidationException("invalid_attachment_record", $"{field} is required.");
        if (value.Contains('\0'))
            throw new DomainValidationException("invalid_attachment_record", $"{field} cannot contain NUL characters.");

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
            throw new DomainValidationException("invalid_attachment_record", $"{field} exceeds max length of {maxLength}.");

        return trimmed;
    }

    private static string? NormalizeOptional(string? value, int maxLength)
    {
        var normalized = AttributionNormalizer.Normalize(value);
        if (normalized is null)
            return null;
        return normalized.Length <= maxLength ? normalized : normalized[..maxLength];
    }
}
