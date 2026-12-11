using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Catalog.Products.GetProductById;

public record GetProductByIdQuery(Guid Id) : IRequest<ProductDto>, IReadOnlyRequest;
