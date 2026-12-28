namespace Muhaasib.Domain.Sales;

public static class PaymentMode
{
    public const string Cash = "Cash";
    public const string UPI = "UPI";
    public const string DebitCard = "DebitCard";
    public const string CreditCard = "CreditCard";
    public const string Card = "Card"; // Legacy mode retained for historical records
    public const string Credit = "Credit";
    /// <summary>
    /// Redeemed from the customer's savings-scheme liability account (req §8.2, invariant 6).
    /// </summary>
    public const string SavingsRedemption = "SavingsRedemption";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Cash,
        UPI,
        DebitCard,
        CreditCard,
        Card,
        Credit,
        SavingsRedemption
    };

    /// <summary>
    /// Paid tender modes allowed on standalone payments, estimate conversions, and account collections
    /// (excludes <see cref="Credit"/> and <see cref="SavingsRedemption"/>).
    /// </summary>
    public static readonly IReadOnlySet<string> TenderModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Cash,
        UPI,
        DebitCard,
        CreditCard,
        Card
    };

    /// <summary>
    /// Paid tender modes allowed at POS checkout (excludes <see cref="Credit"/>; allows <see cref="SavingsRedemption"/>).
    /// </summary>
    public static readonly IReadOnlySet<string> CheckoutTenderModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Cash,
        UPI,
        DebitCard,
        CreditCard,
        Card,
        SavingsRedemption
    };

    public static string Normalize(string mode)
    {
        var trimmed = mode.Trim();
        if (string.Equals(trimmed, Cash, StringComparison.OrdinalIgnoreCase)) return Cash;
        if (string.Equals(trimmed, UPI, StringComparison.OrdinalIgnoreCase)) return UPI;
        if (string.Equals(trimmed, DebitCard, StringComparison.OrdinalIgnoreCase)) return DebitCard;
        if (string.Equals(trimmed, CreditCard, StringComparison.OrdinalIgnoreCase)) return CreditCard;
        if (string.Equals(trimmed, Card, StringComparison.OrdinalIgnoreCase)) return Card;
        if (string.Equals(trimmed, Credit, StringComparison.OrdinalIgnoreCase)) return Credit;
        if (string.Equals(trimmed, SavingsRedemption, StringComparison.OrdinalIgnoreCase)) return SavingsRedemption;
        return trimmed;
    }
}
