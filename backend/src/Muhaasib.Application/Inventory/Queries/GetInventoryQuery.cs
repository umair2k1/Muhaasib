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
    string Category,
    int StockQty,
    decimal CostPrice,
    decimal EffectiveSellPrice,
    decimal GstRate,
    string? HsnCode,
    string StockStatus,
    int InTransitQty = 0,
    int DamagedQty = 0,
    Guid? ProductVariantId = null,
    int LowStockThreshold = 3);
