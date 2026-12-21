namespace Muhaasib.Domain.Documents;

public static class DocumentAttachmentStatus
{
    public const string Active = "ACTIVE";
    public const string Removed = "REMOVED";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Active,
        Removed
    };

    public static bool TryNormalize(string? value, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var normalized = value.Trim().ToUpperInvariant();
        if (!All.Contains(normalized))
            return false;

        canonical = normalized;
        return true;
    }
}
