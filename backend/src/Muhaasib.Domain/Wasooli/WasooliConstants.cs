namespace Muhaasib.Domain.Wasooli;

public static class WasooliAssignmentStatus
{
    public const string Active = "Active";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Active,
        Completed,
        Cancelled
    };

    public static bool TryNormalize(string? value, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;

        var trimmed = value.Trim();
        if (string.Equals(trimmed, Active, StringComparison.OrdinalIgnoreCase)) { canonical = Active; return true; }
        if (string.Equals(trimmed, Completed, StringComparison.OrdinalIgnoreCase)) { canonical = Completed; return true; }
        if (string.Equals(trimmed, Cancelled, StringComparison.OrdinalIgnoreCase)) { canonical = Cancelled; return true; }
        return false;
    }
}

public static class WasooliCollectionSource
{
    public const string WorkerDeclared = "WorkerDeclared";
    public const string OwnerDirectEntry = "OwnerDirectEntry";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        WorkerDeclared,
        OwnerDirectEntry
    };

    public static bool TryNormalize(string? value, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;

        var trimmed = value.Trim();
        if (string.Equals(trimmed, WorkerDeclared, StringComparison.OrdinalIgnoreCase)) { canonical = WorkerDeclared; return true; }
        if (string.Equals(trimmed, OwnerDirectEntry, StringComparison.OrdinalIgnoreCase)) { canonical = OwnerDirectEntry; return true; }
        return false;
    }
}

public static class WasooliDepositSource
{
    public const string WorkerSubmitted = "WorkerSubmitted";
    public const string OwnerDirectEntry = "OwnerDirectEntry";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        WorkerSubmitted,
        OwnerDirectEntry
    };

    public static bool TryNormalize(string? value, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;

        var trimmed = value.Trim();
        if (string.Equals(trimmed, WorkerSubmitted, StringComparison.OrdinalIgnoreCase)) { canonical = WorkerSubmitted; return true; }
        if (string.Equals(trimmed, OwnerDirectEntry, StringComparison.OrdinalIgnoreCase)) { canonical = OwnerDirectEntry; return true; }
        return false;
    }
}

public static class WasooliDepositStatus
{
    public const string PendingVerification = "PendingVerification";
    public const string Verified = "Verified";
    public const string Rejected = "Rejected";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        PendingVerification,
        Verified,
        Rejected
    };

    public static bool TryNormalize(string? value, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;

        var trimmed = value.Trim();
        if (string.Equals(trimmed, PendingVerification, StringComparison.OrdinalIgnoreCase)) { canonical = PendingVerification; return true; }
        if (string.Equals(trimmed, Verified, StringComparison.OrdinalIgnoreCase)) { canonical = Verified; return true; }
        if (string.Equals(trimmed, Rejected, StringComparison.OrdinalIgnoreCase)) { canonical = Rejected; return true; }
        return false;
    }
}

public static class WorkerCashLedgerEntryType
{
    public const string CollectionDeclared = "CollectionDeclared";
    public const string OwnerDirectEntryIn = "OwnerDirectEntryIn";
    public const string DepositVerified = "DepositVerified";
    public const string OwnerDirectDepositOut = "OwnerDirectDepositOut";
    public const string OpeningBalance = "OpeningBalance";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        CollectionDeclared,
        OwnerDirectEntryIn,
        DepositVerified,
        OwnerDirectDepositOut,
        OpeningBalance
    };
}
