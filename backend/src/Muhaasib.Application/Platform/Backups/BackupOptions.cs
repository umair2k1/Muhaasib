namespace Muhaasib.Application.Platform.Backups;

public sealed class BackupOptions
{
    public const string SectionName = "Backups";

    /// <summary>Optional webhook URL notified when a backup or restore drill fails. Must never receive secrets.</summary>
    public string? FailureAlertWebhookUrl { get; set; }

    /// <summary>Optional HTTP timeout in seconds for failure alert webhooks.</summary>
    public int WebhookTimeoutSeconds { get; set; } = 10;

    /// <summary>Maximum allowed encrypted envelope size in bytes for owner-device downloads / drills.</summary>
    public int MaxBackupArtifactBytes { get; set; } = 100 * 1024 * 1024;

    /// <summary>
    /// Optional PostgreSQL connection string for an isolated scratch database used by restore drills (§19).
    /// When configured, drills perform a full restore + ledger verification inside the scratch database.
    /// </summary>
    public string? ScratchRestoreConnectionString { get; set; }
}
