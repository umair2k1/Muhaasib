using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Catalog;

public static class PriceTier
{
    public const string Retail = "Retail";
    public const string Wholesale = "Wholesale";
    public const string Exchange = "Exchange";

    public static readonly IReadOnlyList<string> All = [Retail, Wholesale, Exchange];

    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return Retail;
        var trimmed = value.Trim();
        if (trimmed.Equals(Retail, StringComparison.OrdinalIgnoreCase)) return Retail;
        if (trimmed.Equals(Wholesale, StringComparison.OrdinalIgnoreCase)) return Wholesale;
        if (trimmed.Equals(Exchange, StringComparison.OrdinalIgnoreCase)) return Exchange;
        throw new DomainValidationException("invalid_price_tier", $"Price tier must be '{Retail}', '{Wholesale}', or '{Exchange}'.");
    }
}
