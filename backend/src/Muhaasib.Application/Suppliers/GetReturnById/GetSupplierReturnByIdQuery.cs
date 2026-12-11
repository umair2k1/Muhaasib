using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Suppliers.GetReturnById;

public record GetSupplierReturnByIdQuery(Guid Id) : IRequest<SupplierReturnDto>, IReadOnlyRequest;
