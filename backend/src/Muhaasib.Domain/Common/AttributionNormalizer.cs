namespace Muhaasib.Domain.Common;

internal static class AttributionNormalizer
{
    public const int MaxLength = 128;

    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Replace("\0", string.Empty, StringComparison.Ordinal).Trim();
        if (trimmed.Length == 0)
            return null;

        return trimmed.Length <= MaxLength ? trimmed : trimmed[..MaxLength];
    }
}
