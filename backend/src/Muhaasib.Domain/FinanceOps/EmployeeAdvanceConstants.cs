using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.FinanceOps;

public static class EmployeeAdvanceType
{
    public const string SalaryAdvance = "SalaryAdvance";
    public const string EmployeeLoan = "EmployeeLoan";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        SalaryAdvance,
        EmployeeLoan
    };

    public static bool IsValid(string? type) => !string.IsNullOrWhiteSpace(type) && All.Contains(type.Trim());

    public static string Normalize(string? type)
    {
        var trimmed = type?.Trim() ?? string.Empty;
        if (string.Equals(trimmed, SalaryAdvance, StringComparison.OrdinalIgnoreCase)) return SalaryAdvance;
        if (string.Equals(trimmed, EmployeeLoan, StringComparison.OrdinalIgnoreCase)) return EmployeeLoan;
        return trimmed;
    }

    public static string ValidateOrThrow(string? type)
    {
        if (string.IsNullOrWhiteSpace(type))
            throw new DomainValidationException("invalid_advance_type", "Advance type is required (SalaryAdvance or EmployeeLoan).");

        var normalized = Normalize(type);
        if (!All.Contains(normalized))
            throw new DomainValidationException("invalid_advance_type", $"Unknown advance type '{type}'. Expected SalaryAdvance or EmployeeLoan.");

        return normalized;
    }
}

public static class EmployeeAdvanceStatus
{
    public const string Approved = "Approved";
    public const string Disbursed = "Disbursed";
    public const string Settled = "Settled";
    public const string Cancelled = "Cancelled";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Approved,
        Disbursed,
        Settled,
        Cancelled
    };

    public static bool IsValid(string? status) => !string.IsNullOrWhiteSpace(status) && All.Contains(status.Trim());

    public static string Normalize(string? status)
    {
        var trimmed = status?.Trim() ?? string.Empty;
        if (string.Equals(trimmed, Approved, StringComparison.OrdinalIgnoreCase)) return Approved;
        if (string.Equals(trimmed, Disbursed, StringComparison.OrdinalIgnoreCase)) return Disbursed;
        if (string.Equals(trimmed, Settled, StringComparison.OrdinalIgnoreCase)) return Settled;
        if (string.Equals(trimmed, Cancelled, StringComparison.OrdinalIgnoreCase)) return Cancelled;
        return trimmed;
    }

    public static string ValidateOrThrow(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
            throw new DomainValidationException("invalid_advance_status", "Advance status is required.");

        var normalized = Normalize(status);
        if (!All.Contains(normalized))
            throw new DomainValidationException("invalid_advance_status", $"Unknown advance status '{status}'.");

        return normalized;
    }
}

public static class EmployeeAdvanceLedgerEntryType
{
    public const string Disbursement = "Disbursement";
    public const string Repayment = "Repayment";
    public const string SalaryDeduction = "SalaryDeduction";
    public const string DisbursementReversal = "DisbursementReversal";
    public const string RepaymentReversal = "RepaymentReversal";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Disbursement,
        Repayment,
        SalaryDeduction,
        DisbursementReversal,
        RepaymentReversal
    };

    public static bool IsValid(string? entryType) => !string.IsNullOrWhiteSpace(entryType) && All.Contains(entryType.Trim());

    public static string Normalize(string? entryType)
    {
        var trimmed = entryType?.Trim() ?? string.Empty;
        if (string.Equals(trimmed, Disbursement, StringComparison.OrdinalIgnoreCase)) return Disbursement;
        if (string.Equals(trimmed, Repayment, StringComparison.OrdinalIgnoreCase)) return Repayment;
        if (string.Equals(trimmed, SalaryDeduction, StringComparison.OrdinalIgnoreCase)) return SalaryDeduction;
        if (string.Equals(trimmed, DisbursementReversal, StringComparison.OrdinalIgnoreCase)) return DisbursementReversal;
        if (string.Equals(trimmed, RepaymentReversal, StringComparison.OrdinalIgnoreCase)) return RepaymentReversal;
        return trimmed;
    }

    public static string ValidateOrThrow(string? entryType)
    {
        if (string.IsNullOrWhiteSpace(entryType))
            throw new DomainValidationException("invalid_advance_ledger_entry_type", "Ledger entry type is required.");

        var normalized = Normalize(entryType);
        if (!All.Contains(normalized))
            throw new DomainValidationException("invalid_advance_ledger_entry_type", $"Unknown employee advance ledger entry type '{entryType}'.");

        return normalized;
    }
}

public static class EmployeeAdvanceLimits
{
    public const decimal MaxAmount = 9999999999999999.99m;
    public const int MaxNotesLength = 1000;
    public const int MaxReferenceLength = 128;
    public const int MaxReasonLength = 500;
    public const int MaxDeviceIdLength = 128;
    public const int MaxOperationIdLength = 128;
}
