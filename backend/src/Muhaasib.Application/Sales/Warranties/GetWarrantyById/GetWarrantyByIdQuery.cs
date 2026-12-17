using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Sales.Warranties.GetWarrantyById;

public record GetWarrantyByIdQuery(Guid Id) : IRequest<WarrantyRegistrationDto>, IRepeatableReadRequest;
