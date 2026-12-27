using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Inventory.Queries;

public record GetInventoryQuery(
    string? Category = null,
    string? StockStatus = null,
    string? Search = null,
    Guid[]? BranchIds = null,
    int Page = 1,
    int PageSize = 50) : IRequest<PagedResult<InventoryLineDto>>, IReportingRequest;

public record InventoryLineDto(
    Guid ProductId,
    Guid BranchId,
    string ProductName,
    string? Category,
    decimal StockQty,
    decimal CostPrice,
    decimal EffectiveSellPrice,
    decimal GstRate,
    string? HsnCode,
    string StockStatus,
    decimal InTransitQty = 0m,
    decimal DamagedQty = 0m,
    Guid? ProductVariantId = null,
    decimal LowStockThreshold = 3m,
    string UnitOfMeasure = "pcs",
    bool AllowDecimalQty = false,
    string? SecondaryUnitOfMeasure = null,
    decimal? SecondaryToBaseFactor = null,
    decimal? Mrp = null,
    decimal? ExchangePrice = null);
