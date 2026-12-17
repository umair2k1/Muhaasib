using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Catalog.Categories.CreateCategory;

public record CreateCategoryCommand(
    string Name,
    string? Description = null,
    IReadOnlyList<CategoryAttributeInput>? Attributes = null) : IRequest<Guid>, IRequiresPermission
{
    public string RequiredPermission => "inventory:manage";
}
