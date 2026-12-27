using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Purchasing.StockIn;

public record StockInCommand(Guid ProductId, decimal Qty, decimal PurchaseRate,
    Guid? SupplierId, string? SupplierName, string? SupplierPhone, string? SupplierAddress,
    DateOnly PurchaseDate, string? SupplierInvoiceNo, IReadOnlyList<string>? Imeis,
    Guid? ProductVariantId = null,
    decimal Freight = 0m,
    decimal PurchaseDiscount = 0m,
    decimal NonCreditableTax = 0m,
    decimal OtherAdjustments = 0m,
    decimal AmountPaid = 0m,
    string? PaymentMode = null,
    Guid? PaymentAccountId = null,
    string? DocumentClassification = null,
    Guid? SupplierPaymentApprovalRequestId = null,
    string? Unit = null,
    Guid? SourceExtractionDraftId = null)
    : IRequest<StockInResult>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "purchases:manage";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "purchases.stock_in";
    public bool IdempotencyRequired => false;
}

public record StockInResult(
    Guid PurchaseId,
    decimal NewStockQty,
    IReadOnlyList<Guid> CreatedImeiIds,
    decimal PooledAverageCost = 0m,
    decimal RecognizedUnitCost = 0m,
    decimal TotalAmount = 0m,
    decimal AmountPaid = 0m,
    decimal OutstandingAmount = 0m,
    string PaymentMode = "Credit",
    Guid? PaymentAccountId = null,
    string DocumentClassification = "UNBILLED",
    Guid? SupplierPaymentApprovalRequestId = null);
