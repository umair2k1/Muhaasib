namespace Muhaasib.Domain.Common;

internal static class AttributionNormalizer
{
    public const int MaxLength = 128;

    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        return trimmed.Length <= MaxLength ? trimmed : trimmed[..MaxLength];
    }
}
