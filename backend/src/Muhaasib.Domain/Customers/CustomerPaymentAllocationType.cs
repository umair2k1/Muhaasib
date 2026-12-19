namespace Muhaasib.Domain.Customers;

public static class CustomerPaymentAllocationType
{
    public const string Manual = "Manual";
    public const string Fifo = "FIFO";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Manual,
        Fifo
    };

    public static string Normalize(string value)
    {
        var trimmed = value.Trim();
        if (string.Equals(trimmed, Manual, StringComparison.OrdinalIgnoreCase)) return Manual;
        if (string.Equals(trimmed, Fifo, StringComparison.OrdinalIgnoreCase)) return Fifo;
        return trimmed;
    }
}
