namespace Muhaasib.Domain.Devices;

/// <summary>
/// Enrollment and authorization lifecycle states for client devices (req §18.2).
/// </summary>
public static class DeviceStatus
{
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string Revoked = "Revoked";

    public static readonly IReadOnlyList<string> All =
    [
        Pending,
        Approved,
        Rejected,
        Revoked
    ];

    public static bool TryNormalize(string? value, out string canonical)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            var trimmed = value.Trim();
            foreach (var status in All)
            {
                if (string.Equals(trimmed, status, StringComparison.OrdinalIgnoreCase))
                {
                    canonical = status;
                    return true;
                }
            }
        }

        canonical = string.Empty;
        return false;
    }
}
