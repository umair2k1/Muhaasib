using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Sales.Search;

public record GetPosProductQuery(Guid Id) : IRequest<PosProductDetailDto>, IReadOnlyRequest;

public record PosProductDetailDto(
    Guid ProductId,
    string Name,
    string? Category,
    decimal SellPrice,
    decimal GstRate,
    string? HsnCode,
    decimal StockQty,
    string StockStatus,
    IReadOnlyList<string> AvailableImeis,
    decimal? WholesalePrice = null,
    decimal? MinimumSellingPrice = null,
    string UnitOfMeasure = "pcs",
    bool AllowDecimalQty = false,
    string? SecondaryUnitOfMeasure = null,
    decimal? SecondaryToBaseFactor = null,
    bool IsSerialized = false,
    decimal? Mrp = null,
    decimal? ExchangePrice = null);
