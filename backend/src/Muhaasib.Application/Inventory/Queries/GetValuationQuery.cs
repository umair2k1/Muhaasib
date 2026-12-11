using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Inventory.Queries;

public record GetValuationQuery(Guid[]? BranchIds = null) : IRequest<ValuationDto>, IReportingRequest;

public record ValuationDto(decimal CostValuation, decimal RetailValuation, decimal PotentialGrossValue);
