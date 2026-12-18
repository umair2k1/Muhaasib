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
    /// Reserved for issue #9 (customer savings scheme). Intentionally excluded from <see cref="All"/>
    /// until savings-liability balance validation and deduction are implemented in #9.
    /// </summary>
    public const string SavingsRedemption = "SavingsRedemption";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Cash,
        UPI,
        DebitCard,
        CreditCard,
        Card,
        Credit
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
        return trimmed;
    }
}
