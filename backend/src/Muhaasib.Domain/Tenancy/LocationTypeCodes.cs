using System.Text.RegularExpressions;

namespace Muhaasib.Domain.Tenancy;

/// <summary>
/// Built-in physical location types and normalization helpers per requirements §4.1.
/// Custom owner-defined location types follow the same code pattern without schema changes.
/// </summary>
public static class LocationTypeCodes
{
    public const string Shop = "Shop";
    public const string Godown = "Godown";
    public const string HomeStorage = "HomeStorage";

    private static readonly Regex CodeRegex = new(@"^[A-Za-z][A-Za-z0-9_-]{1,49}$", RegexOptions.Compiled);

    public static readonly IReadOnlyList<(string Code, string Name, bool MaintainsCashBalance, bool HoldsInventory)> BuiltInDefaults =
    [
        (Shop, "Retail Shop", true, true),
        (Godown, "Godown / Central Warehouse", false, true),
        (HomeStorage, "Home Storage", false, true)
    ];

    public static string Normalize(string? code)
    {
        var trimmed = (code ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            throw new ArgumentException("Location type code is required.", nameof(code));

        if (string.Equals(trimmed, Shop, StringComparison.OrdinalIgnoreCase))
            return Shop;
        if (string.Equals(trimmed, Godown, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "Warehouse", StringComparison.OrdinalIgnoreCase))
            return Godown;
        if (string.Equals(trimmed, HomeStorage, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "home_storage", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "home-storage", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "Home Storage", StringComparison.OrdinalIgnoreCase))
            return HomeStorage;

        if (!CodeRegex.IsMatch(trimmed))
            throw new ArgumentException("Location type code must be 2-50 characters (letters, digits, hyphens, underscores), starting with a letter.", nameof(code));

        return trimmed;
    }

    public static bool IsBuiltIn(string code)
    {
        return string.Equals(code, Shop, StringComparison.OrdinalIgnoreCase)
            || string.Equals(code, Godown, StringComparison.OrdinalIgnoreCase)
            || string.Equals(code, HomeStorage, StringComparison.OrdinalIgnoreCase);
    }

    public static bool DefaultMaintainsCashBalance(string code) =>
        string.Equals(code, Shop, StringComparison.OrdinalIgnoreCase);
}
