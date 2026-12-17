using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Catalog.Categories.GetCategories;

public record GetCategoriesQuery(bool? IsActive = null, string? Search = null)
    : IRequest<IReadOnlyList<CategoryDto>>, IReadOnlyRequest;
