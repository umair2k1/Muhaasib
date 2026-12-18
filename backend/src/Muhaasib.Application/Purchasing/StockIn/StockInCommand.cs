using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Purchasing.StockIn;

public record StockInCommand(Guid ProductId, int Qty, decimal PurchaseRate,
    Guid? SupplierId, string? SupplierName, string? SupplierPhone, string? SupplierAddress,
    DateOnly PurchaseDate, string? SupplierInvoiceNo, IReadOnlyList<string>? Imeis,
    Guid? ProductVariantId = null,
    decimal Freight = 0m,
    decimal PurchaseDiscount = 0m,
    decimal NonCreditableTax = 0m,
    decimal OtherAdjustments = 0m)
    : IRequest<StockInResult>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "purchases:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "purchases.stock_in";
    public bool IdempotencyRequired => false;
}

public record StockInResult(
    Guid PurchaseId,
    int NewStockQty,
    IReadOnlyList<Guid> CreatedImeiIds,
    decimal PooledAverageCost = 0m,
    decimal RecognizedUnitCost = 0m);
