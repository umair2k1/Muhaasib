using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Catalog.Categories.GetCategoryById;

public record GetCategoryByIdQuery(Guid Id) : IRequest<CategoryDto>, IReadOnlyRequest;
