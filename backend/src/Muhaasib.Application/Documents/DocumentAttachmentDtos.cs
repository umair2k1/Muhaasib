namespace Muhaasib.Application.Documents;

public sealed record DocumentAttachmentDto(
    Guid Id,
    Guid? BranchId,
    string OwnerType,
    Guid OwnerId,
    string DocumentKind,
    string OriginalFileName,
    string ContentType,
    long SizeBytes,
    string PlaintextSha256,
    string StorageBucket,
    string StorageKey,
    string StorageSha256,
    bool IsEncrypted,
    int? EncryptionKeyVersion,
    string? EncryptionEnvelopeVersion,
    Guid UploadedByUserId,
    string? UploadedByDeviceId,
    string? OperationId,
    DateTimeOffset UploadedAt,
    string Status,
    Guid? RemovedByUserId,
    string? RemovedByDeviceId,
    DateTimeOffset? RemovedAt,
    string? RemovalReason,
    Guid? ReplacedByAttachmentId);

public sealed record DocumentContentResult(
    DocumentAttachmentDto Metadata,
    byte[] Content);

public sealed record DocumentArchiveIssueDto(
    Guid AttachmentId,
    string OwnerType,
    Guid OwnerId,
    string StorageBucket,
    string StorageKey,
    string IssueCode,
    string Detail);

public sealed record DocumentArchiveVerificationResult(
    int TotalChecked,
    int ValidCount,
    int IssueCount,
    DateTimeOffset VerifiedAt,
    IReadOnlyList<DocumentArchiveIssueDto> Issues);
