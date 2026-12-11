using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Inventory.Queries;

public record GetInventoryCategoriesQuery : IRequest<IReadOnlyList<string>>, IReportingRequest;
