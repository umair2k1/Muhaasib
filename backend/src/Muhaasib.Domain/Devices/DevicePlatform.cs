namespace Muhaasib.Domain.Devices;

/// <summary>
/// Supported client device platforms.
/// </summary>
public static class DevicePlatform
{
    public const string Web = "Web";
    public const string Android = "Android";
    public const string Desktop = "Desktop";
    public const string Other = "Other";

    public static readonly IReadOnlyList<string> All =
    [
        Web,
        Android,
        Desktop,
        Other
    ];

    public static string Normalize(string? value, string? deviceId = null)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            var trimmed = value.Trim();
            foreach (var platform in All)
            {
                if (string.Equals(trimmed, platform, StringComparison.OrdinalIgnoreCase))
                {
                    return platform;
                }
            }

            return trimmed.Length <= 32 ? trimmed : trimmed[..32];
        }

        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            var id = deviceId.Trim();
            if (id.StartsWith("web-", StringComparison.OrdinalIgnoreCase))
                return Web;
            if (id.StartsWith("android-", StringComparison.OrdinalIgnoreCase))
                return Android;
            if (id.StartsWith("desktop-", StringComparison.OrdinalIgnoreCase))
                return Desktop;
        }

        return Other;
    }
}
