using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Purchasing.StockIn;

public record StockInCommand(Guid ProductId, int Qty, decimal PurchaseRate,
    Guid? SupplierId, string? SupplierName, string? SupplierPhone, string? SupplierAddress,
    DateOnly PurchaseDate, string? SupplierInvoiceNo, IReadOnlyList<string>? Imeis)
    : IRequest<StockInResult>, IRequiresPermission, ISerializableRequest
{
    public string RequiredPermission => "purchases:manage";
}

public record StockInResult(Guid PurchaseId, int NewStockQty, IReadOnlyList<Guid> CreatedImeiIds);
