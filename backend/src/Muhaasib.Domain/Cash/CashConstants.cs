using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Cash;

public static class FinancialAccountType
{
    public const string ShopCash = "ShopCash";
    public const string WorkerCash = "WorkerCash";
    public const string Bank = "Bank";
    public const string Upi = "Upi";
    public const string CardClearing = "CardClearing";
    public const string PendingVerificationClearing = "PendingVerificationClearing";
    public const string SupplierPayables = "SupplierPayables";
    public const string CustomerSavingsLiability = "CustomerSavingsLiability";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ShopCash,
        WorkerCash,
        Bank,
        Upi,
        CardClearing,
        PendingVerificationClearing,
        SupplierPayables,
        CustomerSavingsLiability
    };

    /// <summary>
    /// Asset and clearing accounts whose balances live in <c>financial_account_ledger_entries</c>
    /// and support internal transfers. Specialized sub-ledgers (<see cref="WorkerCash"/>,
    /// <see cref="SupplierPayables"/>, <see cref="CustomerSavingsLiability"/>) remain authoritative
    /// in their dedicated ledger tables to prevent double-ledger drift.
    /// </summary>
    public static readonly IReadOnlySet<string> TransferableTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ShopCash,
        Bank,
        Upi,
        CardClearing,
        PendingVerificationClearing
    };

    public static readonly IReadOnlySet<string> LiabilityControlTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        SupplierPayables,
        CustomerSavingsLiability
    };

    public static bool IsValid(string? type)
        => !string.IsNullOrWhiteSpace(type) && All.Contains(type.Trim());

    public static bool TryNormalize(string? type, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(type)) return false;

        var trimmed = type.Trim();
        foreach (var candidate in All)
        {
            if (string.Equals(trimmed, candidate, StringComparison.OrdinalIgnoreCase))
            {
                canonical = candidate;
                return true;
            }
        }

        return false;
    }

    public static string ValidateOrThrow(string? type)
    {
        if (!TryNormalize(type, out var canonical))
        {
            throw new DomainValidationException(
                "invalid_financial_account_type",
                $"Unknown financial account type '{type}'.");
        }

        return canonical;
    }
}

public static class FinancialAccountLedgerEntryType
{
    public const string OpeningBalance = "OpeningBalance";
    public const string TransferOut = "TransferOut";
    public const string TransferIn = "TransferIn";
    public const string TransferReversalOut = "TransferReversalOut";
    public const string TransferReversalIn = "TransferReversalIn";
    public const string PaymentIn = "PaymentIn";
    public const string PaymentOut = "PaymentOut";
    public const string AdjustmentDebit = "AdjustmentDebit";
    public const string AdjustmentCredit = "AdjustmentCredit";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        OpeningBalance,
        TransferOut,
        TransferIn,
        TransferReversalOut,
        TransferReversalIn,
        PaymentIn,
        PaymentOut,
        AdjustmentDebit,
        AdjustmentCredit
    };

    public static readonly IReadOnlySet<string> DebitTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        OpeningBalance,
        TransferIn,
        TransferReversalIn,
        PaymentIn,
        AdjustmentDebit
    };

    public static readonly IReadOnlySet<string> CreditTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        TransferOut,
        TransferReversalOut,
        PaymentOut,
        AdjustmentCredit
    };

    public static bool TryNormalize(string? type, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(type)) return false;

        var trimmed = type.Trim();
        foreach (var candidate in All)
        {
            if (string.Equals(trimmed, candidate, StringComparison.OrdinalIgnoreCase))
            {
                canonical = candidate;
                return true;
            }
        }

        return false;
    }
}

public static class DailyCashSessionStatus
{
    public const string Open = "Open";
    public const string PendingApproval = "PendingApproval";
    public const string Closed = "Closed";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Open,
        PendingApproval,
        Closed
    };

    public static bool TryNormalize(string? status, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(status)) return false;

        var trimmed = status.Trim();
        foreach (var candidate in All)
        {
            if (string.Equals(trimmed, candidate, StringComparison.OrdinalIgnoreCase))
            {
                canonical = candidate;
                return true;
            }
        }

        return false;
    }
}

public static class DailyCashSessionEventType
{
    public const string Opened = "Opened";
    public const string ClosingSubmitted = "ClosingSubmitted";
    public const string ClosingApproved = "ClosingApproved";
    public const string ClosingRejected = "ClosingRejected";
    public const string DayReopened = "DayReopened";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Opened,
        ClosingSubmitted,
        ClosingApproved,
        ClosingRejected,
        DayReopened
    };

    public static bool TryNormalize(string? eventType, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(eventType)) return false;

        var trimmed = eventType.Trim();
        foreach (var candidate in All)
        {
            if (string.Equals(trimmed, candidate, StringComparison.OrdinalIgnoreCase))
            {
                canonical = candidate;
                return true;
            }
        }

        return false;
    }
}

public static class CashLimits
{
    public const int MaxCodeLength = 32;
    public const int MaxNameLength = 120;
    public const int MaxBankNameLength = 120;
    public const int MaxLast4Length = 4;
    public const int MaxUpiVpaLength = 120;
    public const int MaxReferenceLength = 120;
    public const int MaxNotesLength = 500;
    public const int MaxReasonLength = 500;
    public const int MaxTransferNumberLength = 48;
    public const int MaxDeviceIdLength = 128;
    public const int MaxOperationIdLength = 128;
    public const decimal MaxAmount = 9_999_999_999_999_999.99m;
}
