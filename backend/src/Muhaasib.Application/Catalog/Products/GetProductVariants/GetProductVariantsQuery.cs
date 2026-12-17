using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Catalog.Products.GetProductVariants;

public record GetProductVariantsQuery(Guid ProductId, bool? IsActive = null)
    : IRequest<IReadOnlyList<ProductVariantDto>>, IReadOnlyRequest;
