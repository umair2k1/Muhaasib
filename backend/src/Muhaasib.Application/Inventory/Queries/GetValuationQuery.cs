using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Inventory.Queries;

public record GetValuationQuery(Guid[]? BranchIds = null) : IRequest<ValuationDto>, IReportingRequest;

public record VariantValuationDto(
    Guid ProductId,
    Guid? ProductVariantId,
    string ProductName,
    string? VariantName,
    string? Sku,
    string Category,
    decimal TotalQty,
    decimal PooledAverageCost,
    decimal CostValuation,
    decimal RetailValuation,
    decimal PotentialGrossValue);

public record ValuationDto(
    decimal CostValuation,
    decimal RetailValuation,
    decimal PotentialGrossValue,
    IReadOnlyList<VariantValuationDto>? Variants = null);
