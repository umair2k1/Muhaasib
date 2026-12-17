using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Catalog;

public static class AttributeDataTypes
{
    public const string Text = "text";
    public const string Number = "number";
    public const string Enum = "enum";
    public const string Date = "date";

    public static readonly IReadOnlyList<string> All = new[] { Text, Number, Enum, Date };

    public static bool IsValid(string? value)
        => !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim().ToLowerInvariant());

    public static string Normalize(string? value)
    {
        var normalized = value?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!All.Contains(normalized))
        {
            throw new DomainValidationException(
                "invalid_attribute_data_type",
                $"Attribute data type '{value}' is invalid. Allowed values: {string.Join(", ", All)}.");
        }

        return normalized;
    }
}
