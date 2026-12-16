namespace Muhaasib.Domain.Security;

/// <summary>
/// Canonical lifecycle statuses for versioned tenant encryption keys (§18.3).
/// </summary>
public static class EncryptionKeyStatus
{
    public const string Active = "Active";
    public const string Rotated = "Rotated";
    public const string Revoked = "Revoked";

    public static bool TryNormalize(string? value, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        switch (value.Trim().ToLowerInvariant())
        {
            case "active":
                canonical = Active;
                return true;
            case "rotated":
                canonical = Rotated;
                return true;
            case "revoked":
                canonical = Revoked;
                return true;
            default:
                return false;
        }
    }
}
