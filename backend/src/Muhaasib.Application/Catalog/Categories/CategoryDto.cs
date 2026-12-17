namespace Muhaasib.Application.Catalog.Categories;

public record CategoryAttributeDto(
    Guid Id,
    string Key,
    string Name,
    string DataType,
    bool IsRequired,
    string? Unit,
    IReadOnlyList<string> AllowedValues,
    int SortOrder);

public record CategoryDto(
    Guid Id,
    string Name,
    string? Description,
    bool IsActive,
    IReadOnlyList<CategoryAttributeDto> Attributes);

public record CategoryAttributeInput(
    string? Key,
    string Name,
    string DataType,
    bool IsRequired = false,
    string? Unit = null,
    IReadOnlyList<string>? AllowedValues = null,
    int SortOrder = 0);
