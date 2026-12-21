namespace Muhaasib.Application.Abstractions;

/// <summary>
/// Provider-agnostic S3-compatible object storage configuration (§16.1).
/// No vendor-specific SDK assumptions or hardcoded bucket names in application logic.
/// </summary>
public sealed class ObjectStorageOptions
{
    public const string SectionName = "ObjectStorage";

    public string ServiceUrl { get; set; } = "http://localhost:9000";
    public string AccessKey { get; set; } = "storeos_minio";
    public string SecretKey { get; set; } = "storeos_minio_password";
    public string? Region { get; set; }
    public bool ForcePathStyle { get; set; } = true;
    public int TimeoutSeconds { get; set; } = 10;
    public int MaxErrorRetry { get; set; } = 1;

    public string MediaBucket { get; set; } = "muhaasib-media";
    public string BackupsBucket { get; set; } = "muhaasib-backups";
    public string DocumentsBucket { get; set; } = "muhaasib-documents";
    public long MaxAttachmentSizeBytes { get; set; } = 10L * 1024 * 1024;
}
