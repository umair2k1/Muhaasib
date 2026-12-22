using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.FinanceOps;

public static class ExpensePaymentMode
{
    public const string Cash = "Cash";
    public const string UPI = "UPI";
    public const string BankTransfer = "BankTransfer";
    public const string Cheque = "Cheque";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Cash,
        UPI,
        BankTransfer,
        Cheque
    };

    public static bool IsValid(string? mode) => !string.IsNullOrWhiteSpace(mode) && All.Contains(mode.Trim());

    public static string Normalize(string? mode)
    {
        var trimmed = mode?.Trim() ?? string.Empty;
        if (string.Equals(trimmed, Cash, StringComparison.OrdinalIgnoreCase)) return Cash;
        if (string.Equals(trimmed, UPI, StringComparison.OrdinalIgnoreCase)) return UPI;
        if (string.Equals(trimmed, BankTransfer, StringComparison.OrdinalIgnoreCase)) return BankTransfer;
        if (string.Equals(trimmed, Cheque, StringComparison.OrdinalIgnoreCase)) return Cheque;
        return trimmed;
    }

    public static string ValidateOrThrow(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode))
            throw new DomainValidationException("invalid_payment_mode", "Payment mode is required.");

        var normalized = Normalize(mode);
        if (!All.Contains(normalized))
            throw new DomainValidationException("invalid_payment_mode", $"Unknown expense payment mode '{mode}'.");

        return normalized;
    }
}
