using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Catalog.Categories.UpdateCategory;

public record UpdateCategoryCommand(
    Guid Id,
    string? Name = null,
    string? Description = null,
    bool? IsActive = null,
    IReadOnlyList<CategoryAttributeInput>? Attributes = null) : IRequest, IRequiresPermission
{
    public string RequiredPermission => "inventory:manage";
}
