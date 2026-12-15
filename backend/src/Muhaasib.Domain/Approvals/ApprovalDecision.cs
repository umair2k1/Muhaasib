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
        !string.IsNullOrWhiteSpace(decision) &&
        All.Contains(decision, StringComparer.OrdinalIgnoreCase);
}
