using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Catalog;

public record CategoryAttributeSpec(
    string Key,
    string Name,
    string DataType,
    bool IsRequired = false,
    string? Unit = null,
    IEnumerable<string>? AllowedValues = null,
    int SortOrder = 0);

public class ProductCategory
{
    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public string Name { get; private set; } = default!;
    public string? Description { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset CreatedAt { get; private set; }
    public uint RowVersion { get; private set; }

    private readonly List<CategoryAttribute> _attributes = new();
    public IReadOnlyCollection<CategoryAttribute> Attributes => _attributes.AsReadOnly();

    private ProductCategory() { }

    public static ProductCategory Create(
        Guid tenantId,
        string name,
        string? description = null,
        DateTimeOffset? createdAt = null)
    {
        var trimmedName = ValidateName(name);
        var trimmedDesc = NormalizeDescription(description);

        return new ProductCategory
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Name = trimmedName,
            Description = trimmedDesc,
            IsActive = true,
            CreatedAt = createdAt ?? TimeProvider.System.GetUtcNow()
        };
    }

    public static ProductCategory Rehydrate(
        Guid id,
        Guid tenantId,
        string name,
        string? description,
        bool isActive,
        DateTimeOffset createdAt)
    {
        return new ProductCategory
        {
            Id = id,
            TenantId = tenantId,
            Name = ValidateName(name),
            Description = NormalizeDescription(description),
            IsActive = isActive,
            CreatedAt = createdAt
        };
    }

    public void Rename(string name) => Name = ValidateName(name);

    public void UpdateDescription(string? description) => Description = NormalizeDescription(description);

    public void Activate() => IsActive = true;
    public void Deactivate() => IsActive = false;

    public CategoryAttribute AddAttribute(CategoryAttributeSpec spec, DateTimeOffset? createdAt = null)
    {
        var attr = CategoryAttribute.Create(
            TenantId,
            Id,
            spec.Key,
            spec.Name,
            spec.DataType,
            spec.IsRequired,
            spec.Unit,
            spec.AllowedValues,
            spec.SortOrder,
            createdAt);

        if (_attributes.Any(a => string.Equals(a.Key, attr.Key, StringComparison.OrdinalIgnoreCase)))
        {
            throw new DomainValidationException(
                "duplicate_category_attribute_key",
                $"Category '{Name}' already has an attribute with key '{attr.Key}'.");
        }

        _attributes.Add(attr);
        return attr;
    }

    public void ReplaceAttributes(IEnumerable<CategoryAttributeSpec> specs, DateTimeOffset? createdAt = null)
    {
        _attributes.Clear();
        var order = 0;
        foreach (var spec in specs)
        {
            var effectiveSpec = spec.SortOrder == 0 ? spec with { SortOrder = order } : spec;
            AddAttribute(effectiveSpec, createdAt);
            order++;
        }
    }

    private static string ValidateName(string name)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length > 100)
        {
            throw new DomainValidationException(
                "invalid_product_category",
                "Product category name is required and must be 100 characters or fewer.");
        }

        return trimmed;
    }

    private static string? NormalizeDescription(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return null;
        var trimmed = description.Trim();
        if (trimmed.Length > 500)
        {
            throw new DomainValidationException(
                "invalid_category_description",
                "Category description must be 500 characters or fewer.");
        }

        return trimmed;
    }
}
