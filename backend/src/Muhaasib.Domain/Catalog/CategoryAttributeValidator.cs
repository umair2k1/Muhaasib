using System.Globalization;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Catalog;

public static class CategoryAttributeValidator
{
    public static Dictionary<string, string> ValidateAndNormalize(
        IReadOnlyCollection<CategoryAttribute> definitions,
        IReadOnlyDictionary<string, string?>? providedValues)
    {
        var normalizedInput = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (providedValues != null)
        {
            foreach (var (rawKey, rawVal) in providedValues)
            {
                var key = rawKey?.Trim().ToLowerInvariant() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(key))
                {
                    throw new DomainValidationException("invalid_attribute_key", "Attribute key cannot be empty.");
                }

                if (!normalizedInput.TryAdd(key, rawVal))
                {
                    throw new DomainValidationException(
                        "duplicate_attribute_key",
                        $"Duplicate attribute key '{key}' was provided.");
                }
            }
        }

        var defsByKey = definitions.ToDictionary(d => d.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var key in normalizedInput.Keys)
        {
            if (!defsByKey.ContainsKey(key))
            {
                throw new DomainValidationException(
                    "unknown_category_attribute",
                    $"Attribute '{key}' is not defined for this category.");
            }
        }

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var def in definitions)
        {
            normalizedInput.TryGetValue(def.Key, out var rawValue);
            var trimmed = rawValue?.Trim();

            if (string.IsNullOrWhiteSpace(trimmed))
            {
                if (def.IsRequired)
                {
                    throw new DomainValidationException(
                        "missing_required_attribute",
                        $"Required attribute '{def.Name}' ({def.Key}) is missing.");
                }

                continue;
            }

            result[def.Key] = ValidateSingleValue(def, trimmed);
        }

        return result;
    }

    private static string ValidateSingleValue(CategoryAttribute def, string value)
    {
        switch (def.DataType)
        {
            case AttributeDataTypes.Text:
                return value;

            case AttributeDataTypes.Number:
                if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var num))
                {
                    throw new DomainValidationException(
                        "invalid_attribute_value",
                        $"Attribute '{def.Name}' ({def.Key}) must be a valid number.");
                }
                return num.ToString(CultureInfo.InvariantCulture);

            case AttributeDataTypes.Date:
                if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                    && !DateOnly.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                {
                    throw new DomainValidationException(
                        "invalid_attribute_value",
                        $"Attribute '{def.Name}' ({def.Key}) must be a valid date (yyyy-MM-dd).");
                }
                return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            case AttributeDataTypes.Enum:
                var matched = def.AllowedValues.FirstOrDefault(
                    a => string.Equals(a, value, StringComparison.OrdinalIgnoreCase));
                if (matched == null)
                {
                    throw new DomainValidationException(
                        "invalid_attribute_value",
                        $"Attribute '{def.Name}' ({def.Key}) must be one of: {string.Join(", ", def.AllowedValues)}.");
                }
                return matched;

            default:
                throw new DomainValidationException(
                    "invalid_attribute_data_type",
                    $"Unsupported attribute data type '{def.DataType}'.");
        }
    }
}
