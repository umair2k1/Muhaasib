using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Savings;

public static class SavingsAccountStatus
{
    public const string Active = "Active";
    public const string Closed = "Closed";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Active,
        Closed
    };

    public static bool TryNormalize(string? value, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var trimmed = value.Trim();
        if (trimmed.Equals(Active, StringComparison.OrdinalIgnoreCase)) { canonical = Active; return true; }
        if (trimmed.Equals(Closed, StringComparison.OrdinalIgnoreCase)) { canonical = Closed; return true; }
        return false;
    }
}

public static class SavingsLedgerEntryType
{
    public const string Deposit = "Deposit";
    public const string Redemption = "Redemption";
    public const string RedemptionReversal = "RedemptionReversal";
    public const string Withdrawal = "Withdrawal";
    public const string TransferOut = "TransferOut";
    public const string TransferIn = "TransferIn";
    public const string UdhaarSettlement = "UdhaarSettlement";
    public const string Bonus = "Bonus";
    public const string OpeningBalance = "OpeningBalance";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Deposit,
        Redemption,
        RedemptionReversal,
        Withdrawal,
        TransferOut,
        TransferIn,
        UdhaarSettlement,
        Bonus,
        OpeningBalance
    };

    public static readonly IReadOnlySet<string> CreditTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        Deposit,
        RedemptionReversal,
        TransferIn,
        Bonus,
        OpeningBalance
    };

    public static readonly IReadOnlySet<string> DebitTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        Redemption,
        Withdrawal,
        TransferOut,
        UdhaarSettlement
    };

    public static readonly IReadOnlySet<string> OwnerApprovalRequiredTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        Withdrawal,
        TransferOut,
        UdhaarSettlement
    };

    public static bool TryNormalize(string? value, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var trimmed = value.Trim();
        foreach (var candidate in All)
        {
            if (trimmed.Equals(candidate, StringComparison.OrdinalIgnoreCase))
            {
                canonical = candidate;
                return true;
            }
        }
        return false;
    }
}

public static class SavingsPaymentMode
{
    public const string Cash = "Cash";
    public const string UPI = "UPI";
    public const string BankTransfer = "BankTransfer";
    public const string DebitCard = "DebitCard";
    public const string CreditCard = "CreditCard";
    public const string Cheque = "Cheque";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Cash,
        UPI,
        BankTransfer,
        DebitCard,
        CreditCard,
        Cheque
    };

    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new DomainValidationException("invalid_savings_payment_mode", "Payment mode is required.");

        var trimmed = value.Trim();
        foreach (var candidate in All)
        {
            if (trimmed.Equals(candidate, StringComparison.OrdinalIgnoreCase))
                return candidate;
        }

        throw new DomainValidationException(
            "invalid_savings_payment_mode",
            $"Invalid savings payment mode '{value}'. Allowed: Cash, UPI, BankTransfer, DebitCard, CreditCard, Cheque.");
    }
}

public static class SavingsGiftType
{
    public const string WithPurchase = "WithPurchase";
    public const string SpecialOccasion = "SpecialOccasion";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        WithPurchase,
        SpecialOccasion
    };

    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new DomainValidationException("invalid_savings_gift_type", "Gift type is required.");

        var trimmed = value.Trim();
        if (trimmed.Equals(WithPurchase, StringComparison.OrdinalIgnoreCase)) return WithPurchase;
        if (trimmed.Equals(SpecialOccasion, StringComparison.OrdinalIgnoreCase)) return SpecialOccasion;

        throw new DomainValidationException(
            "invalid_savings_gift_type",
            $"Invalid savings gift type '{value}'. Allowed: WithPurchase, SpecialOccasion.");
    }
}

public static class SavingsLimits
{
    public const int MaxNotesLength = 500;
    public const int MaxReferenceLength = 128;
    public const int MaxOccasionNameLength = 120;
    public const int MaxItemDescriptionLength = 250;
    public const int MaxDeviceIdLength = 128;
    public const int MaxOperationIdLength = 128;
    public const decimal DefaultBenefitDiscountPercent = 5.00m;
    public const bool DefaultAllowDiscountStacking = false;
    public const string SettingsKey = "savings_scheme_policy";
}
