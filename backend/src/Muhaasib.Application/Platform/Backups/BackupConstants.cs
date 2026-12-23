namespace Muhaasib.Application.Platform.Backups;

public static class BackupConstants
{
    public const string CurrentSchemaVersion = "2.0";
    public const string LegacySchemaVersion = "1.0";
    public const string PayloadKind = "tenant_backup";
    public const string PackageFormatVersion = "1.0";
    public const string DefaultBackupsBucket = "muhaasib-backups";

    public static bool IsSupportedSchemaVersion(string? version)
        => string.Equals(version, CurrentSchemaVersion, StringComparison.Ordinal)
           || string.Equals(version, LegacySchemaVersion, StringComparison.Ordinal);
}
