using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Sales.Search;

public record PosSearchQuery(string Q) : IRequest<IReadOnlyList<PosSearchResultDto>>, IReadOnlyRequest;

public record PosSearchResultDto(
    Guid ProductId,
    string Name,
    string? Category,
    decimal SellPrice,
    decimal GstRate,
    string? HsnCode,
    decimal StockQty,
    string StockStatus,
    decimal? WholesalePrice = null,
    decimal? MinimumSellingPrice = null,
    string UnitOfMeasure = "pcs",
    bool AllowDecimalQty = false,
    string? SecondaryUnitOfMeasure = null,
    decimal? SecondaryToBaseFactor = null,
    bool IsSerialized = false,
    decimal? Mrp = null,
    decimal? ExchangePrice = null);
