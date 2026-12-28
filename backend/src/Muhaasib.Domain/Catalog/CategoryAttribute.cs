using System.Text.RegularExpressions;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Catalog;

public partial class CategoryAttribute
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid CategoryId { get; private set; }
    public string Key { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public string DataType { get; private set; } = AttributeDataTypes.Text;
    public bool IsRequired { get; private set; }
    public string? Unit { get; private set; }
    public List<string> AllowedValues { get; private set; } = new();
    public int SortOrder { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private CategoryAttribute() { }

    public static CategoryAttribute Create(
        Guid tenantId,
        Guid categoryId,
        string key,
        string name,
        string dataType,
        bool isRequired = false,
        string? unit = null,
        IEnumerable<string>? allowedValues = null,
        int sortOrder = 0,
        DateTimeOffset? createdAt = null)
    {
        var trimmedName = name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedName) || trimmedName.Length > 100)
        {
            throw new DomainValidationException(
                "invalid_attribute_name",
                "Attribute name is required and must be 100 characters or fewer.");
        }

        var normalizedKey = NormalizeKey(string.IsNullOrWhiteSpace(key) ? DeriveKey(trimmedName) : key);
        var normalizedType = AttributeDataTypes.Normalize(dataType);
        var normalizedUnit = string.IsNullOrWhiteSpace(unit) ? null : unit.Trim();
        if (normalizedUnit is { Length: > 30 })
        {
            throw new DomainValidationException(
                "invalid_attribute_unit",
                "Attribute unit must be 30 characters or fewer.");
        }

        var cleanedAllowed = NormalizeAllowedValues(normalizedType, allowedValues);

        return new CategoryAttribute
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            CategoryId = categoryId,
            Key = normalizedKey,
            Name = trimmedName,
            DataType = normalizedType,
            IsRequired = isRequired,
            Unit = normalizedUnit,
            AllowedValues = cleanedAllowed,
            SortOrder = sortOrder,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow()
        };
    }

    public static CategoryAttribute Rehydrate(
        Guid id,
        Guid tenantId,
        Guid categoryId,
        string key,
        string name,
        string dataType,
        bool isRequired,
        string? unit,
        IEnumerable<string>? allowedValues,
        int sortOrder,
        DateTimeOffset createdAt)
    {
        var normalizedType = AttributeDataTypes.Normalize(dataType);
        return new CategoryAttribute
        {
            Id = id,
            TenantId = tenantId,
            CategoryId = categoryId,
            Key = NormalizeKey(key),
            Name = name.Trim(),
            DataType = normalizedType,
            IsRequired = isRequired,
            Unit = string.IsNullOrWhiteSpace(unit) ? null : unit.Trim(),
            AllowedValues = NormalizeAllowedValues(normalizedType, allowedValues),
            SortOrder = sortOrder,
            CreatedAt = createdAt
        };
    }

    public static string NormalizeKey(string key)
    {
        var normalized = key?.Trim().ToLowerInvariant() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Length > 64 || !KeyPattern().IsMatch(normalized))
        {
            throw new DomainValidationException(
                "invalid_attribute_key",
                "Attribute key must be 1-64 lowercase alphanumeric characters, underscores, or hyphens, starting with an alphanumeric character.");
        }

        return normalized;
    }

    private static string DeriveKey(string name)
    {
        var slug = NonKeyChars().Replace(name.Trim().ToLowerInvariant(), "_").Trim('_');
        return string.IsNullOrEmpty(slug) ? "attr" : slug.Length > 64 ? slug[..64] : slug;
    }

    private static List<string> NormalizeAllowedValues(string dataType, IEnumerable<string>? allowedValues)
    {
        var distinct = (allowedValues ?? Array.Empty<string>())
            .Select(v => v?.Trim() ?? string.Empty)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (dataType == AttributeDataTypes.Enum && distinct.Count == 0)
        {
            throw new DomainValidationException(
                "enum_allowed_values_required",
                "Enum attributes must define at least one allowed value.");
        }

        return dataType == AttributeDataTypes.Enum ? distinct : new List<string>();
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]*$")]
    private static partial Regex KeyPattern();

    [GeneratedRegex("[^a-z0-9_-]+")]
    private static partial Regex NonKeyChars();
}
