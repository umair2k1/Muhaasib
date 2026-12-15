namespace Muhaasib.Domain.Approvals;

public static class ApprovalDecision
{
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string Cancelled = "Cancelled";

    public static readonly IReadOnlyList<string> All =
    [
        Pending,
        Approved,
        Rejected,
        Cancelled
    ];

    public static bool IsValid(string? decision) =>
        TryNormalize(decision, out _);

    public static bool TryNormalize(string? decision, out string canonical)
    {
        if (!string.IsNullOrWhiteSpace(decision))
        {
            var trimmed = decision.Trim();
            foreach (var candidate in All)
            {
                if (string.Equals(candidate, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    canonical = candidate;
                    return true;
                }
            }
        }

        canonical = string.Empty;
        return false;
    }
}
