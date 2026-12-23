using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Platform;

/// <summary>
/// Records download/delivery of an encrypted backup artifact to an approved owner device (§19).
/// </summary>
public class BackupDeliveryReceipt
{
    public const int MaxDeviceIdLength = 128;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid BackupRecordId { get; private set; }
    public string DeviceId { get; private set; } = default!;
    public Guid DownloadedByUserId { get; private set; }
    public DateTimeOffset DownloadedAt { get; private set; }

    private BackupDeliveryReceipt() { }

    public static BackupDeliveryReceipt Create(
        Guid tenantId,
        Guid backupRecordId,
        string deviceId,
        Guid downloadedByUserId,
        DateTimeOffset downloadedAt,
        Guid? id = null)
    {
        if (tenantId == Guid.Empty)
            throw new DomainValidationException("invalid_backup_delivery", "TenantId is required.");
        if (backupRecordId == Guid.Empty)
            throw new DomainValidationException("invalid_backup_delivery", "BackupRecordId is required.");
        if (downloadedByUserId == Guid.Empty)
            throw new DomainValidationException("invalid_backup_delivery", "DownloadedByUserId is required.");

        var normalizedDeviceId = AttributionNormalizer.Normalize(deviceId);
        if (string.IsNullOrWhiteSpace(normalizedDeviceId))
            throw new DomainValidationException("invalid_backup_delivery", "DeviceId is required.");

        return new BackupDeliveryReceipt
        {
            Id = id ?? Guid.NewGuid(),
            TenantId = tenantId,
            BackupRecordId = backupRecordId,
            DeviceId = normalizedDeviceId.Length <= MaxDeviceIdLength
                ? normalizedDeviceId
                : normalizedDeviceId[..MaxDeviceIdLength],
            DownloadedByUserId = downloadedByUserId,
            DownloadedAt = downloadedAt
        };
    }
}
