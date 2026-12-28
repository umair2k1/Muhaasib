namespace Muhaasib.Application.Platform.LogoUpload;

public static class LogoKeyValidator
{
    public static string StripKnownBucketPrefix(string raw, string? configuredMediaBucket)
    {
        var trimmed = raw.Trim();
        var resolvedMediaBucket = string.IsNullOrWhiteSpace(configuredMediaBucket)
            ? "muhaasib-media"
            : configuredMediaBucket.Trim();

        var configuredPrefix = $"{resolvedMediaBucket}/";
        if (trimmed.StartsWith(configuredPrefix, StringComparison.OrdinalIgnoreCase))
            return trimmed[configuredPrefix.Length..];

        if (trimmed.StartsWith("muhaasib-media/", StringComparison.OrdinalIgnoreCase))
            return trimmed["muhaasib-media/".Length..];

        if (trimmed.StartsWith("storeos-media/", StringComparison.OrdinalIgnoreCase))
            return trimmed["storeos-media/".Length..];

        return trimmed;
    }

    public static bool TryNormalizeAndValidate(
        Guid tenantId,
        string? rawKeyOrUrl,
        string? configuredMediaBucket,
        out string? normalizedKey)
    {
        normalizedKey = null;
        if (tenantId == Guid.Empty || string.IsNullOrWhiteSpace(rawKeyOrUrl))
            return false;

        var candidate = StripKnownBucketPrefix(rawKeyOrUrl, configuredMediaBucket);
        if (string.IsNullOrWhiteSpace(candidate))
            return false;

        if (candidate.StartsWith('/') || candidate.Contains('\\') || candidate.Contains('\0') || candidate.Contains("..", StringComparison.Ordinal))
            return false;

        foreach (var ch in candidate)
        {
            if (char.IsControl(ch))
                return false;
        }

        var expectedPrefix = $"tenants/{tenantId}/branding/";
        if (!candidate.StartsWith(expectedPrefix, StringComparison.Ordinal))
            return false;

        if (candidate.Length <= expectedPrefix.Length)
            return false;

        normalizedKey = candidate;
        return true;
    }
}
