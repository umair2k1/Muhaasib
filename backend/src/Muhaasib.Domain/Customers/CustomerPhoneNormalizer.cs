namespace Muhaasib.Domain.Customers;

/// <summary>
/// Normalizes phone numbers for duplicate customer identity detection (issue #123, req §7.1).
/// Strips formatting separators and canonicalizes standard Indian mobile prefixes (+91 / leading 0)
/// to their 10-digit subscriber number so "+91 98765-43210", "09876543210", and "9876543210" match.
/// </summary>
public static class CustomerPhoneNormalizer
{
    public static string? Normalize(string? rawPhone)
    {
        if (string.IsNullOrWhiteSpace(rawPhone))
            return null;

        var digits = new string(rawPhone.Where(char.IsDigit).ToArray());
        if (digits.Length == 0)
            return null;

        if (digits.Length == 14 && digits.StartsWith("0091", StringComparison.Ordinal))
            return digits[4..];

        if (digits.Length == 12 && digits.StartsWith("91", StringComparison.Ordinal))
            return digits[2..];

        if (digits.Length == 11 && digits.StartsWith('0'))
            return digits[1..];

        return digits;
    }
}
