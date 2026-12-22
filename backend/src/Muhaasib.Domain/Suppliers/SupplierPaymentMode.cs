namespace Muhaasib.Domain.Suppliers;

public static class SupplierPaymentMode
{
    public const string Cash = "Cash";
    public const string UPI = "UPI";
    public const string BankTransfer = "BankTransfer";
    public const string Cheque = "Cheque";
    public const string Credit = "Credit";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Cash, UPI, BankTransfer, Cheque, Credit
    };

    public static bool IsValid(string? mode) => !string.IsNullOrWhiteSpace(mode) && All.Contains(mode.Trim());

    public static string Normalize(string? mode)
    {
        var trimmed = mode?.Trim() ?? string.Empty;
        if (string.Equals(trimmed, Cash, StringComparison.OrdinalIgnoreCase)) return Cash;
        if (string.Equals(trimmed, UPI, StringComparison.OrdinalIgnoreCase)) return UPI;
        if (string.Equals(trimmed, BankTransfer, StringComparison.OrdinalIgnoreCase)) return BankTransfer;
        if (string.Equals(trimmed, Cheque, StringComparison.OrdinalIgnoreCase)) return Cheque;
        if (string.Equals(trimmed, Credit, StringComparison.OrdinalIgnoreCase)) return Credit;
        return trimmed;
    }
}
