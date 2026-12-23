namespace Muhaasib.Domain.Platform;

/// <summary>
/// Canonical backup cadence values (§19).
/// </summary>
public static class BackupCadence
{
    public const string Daily = "Daily";
    public const string Weekly = "Weekly";
    public const string Manual = "Manual";

    public static readonly IReadOnlyList<string> All = [Daily, Weekly, Manual];

    public static string Normalize(string? value)
    {
        var normalized = value?.Trim();
        return normalized?.ToLowerInvariant() switch
        {
            "daily" => Daily,
            "weekly" => Weekly,
            "manual" => Manual,
            _ => throw new ArgumentException($"Unsupported backup cadence '{value}'. Must be Daily, Weekly, or Manual.", nameof(value))
        };
    }
}

/// <summary>
/// Execution status for a backup artifact run.
/// </summary>
public static class BackupStatus
{
    public const string Succeeded = "Succeeded";
    public const string Failed = "Failed";
}

/// <summary>
/// Result status of a backup restore-drill verification check.
/// </summary>
public static class BackupVerificationStatus
{
    public const string Passed = "Passed";
    public const string Failed = "Failed";
}

/// <summary>
/// Severity levels for backup and restore-drill failure alerts.
/// </summary>
public static class BackupAlertSeverity
{
    public const string Warning = "Warning";
    public const string Critical = "Critical";
}

/// <summary>
/// Integrity metadata bundled inside an encrypted backup package (§19) so restores can validate
/// tenant identity, schema/migration version, and payload checksum before modifying live data.
/// </summary>
public sealed record BackupIntegrityMetadata(
    string SchemaVersion,
    string DbMigrationVersion,
    Guid TenantId,
    string BusinessName,
    int BranchCount,
    DateTimeOffset ExportedAt,
    string Cadence,
    string PlaintextSha256);
