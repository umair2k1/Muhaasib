using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Inventory.Queries;

public record GetLowStockQuery(Guid[]? BranchIds = null) : IRequest<IReadOnlyList<InventoryLineDto>>, IReportingRequest;
