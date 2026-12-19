using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Sales.Checkout;

namespace Muhaasib.Application.Sales.ExchangeSale;

public record ExchangeSaleCommand(
    Guid OriginalSaleId,
    IReadOnlyList<Guid> ReturnSaleItemIds,
    IReadOnlyList<CheckoutCartLine> ReplacementLines,
    string Reason,
    decimal? ReturnAmount = null,
    IReadOnlyList<Guid>? DamagedSaleItemIds = null,
    Guid? ReturnBranchId = null,
    decimal ReplacementInvoiceDiscount = 0m,
    IReadOnlyList<CheckoutPayment>? SettlementPayments = null,
    decimal? RefundSettlementAmount = null,
    string? RefundSettlementPaymentMode = null,
    string? Description = null,
    Guid? BelowMspApprovalRequestId = null,
    Guid? ExcessDiscountApprovalRequestId = null,
    Guid? CreditLimitApprovalRequestId = null
) : IRequest<ExchangeSaleResult>, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "sales:refund";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "pos.exchange";
    public bool IdempotencyRequired { get; init; } = true;
}

public record ExchangeSaleResult(
    Guid ExchangeId,
    Guid OriginalSaleId,
    string OriginalInvoiceNumber,
    Guid ReplacementSaleId,
    string ReplacementInvoiceNumber,
    decimal ReturnAmount,
    decimal ReplacementAmount,
    decimal NetDifference,
    string Direction,
    decimal SettlementAmount,
    string? SettlementPaymentMode,
    bool IsWholeOriginalSaleReturned,
    DateTimeOffset CreatedAt,
    CreditLimitWarningDto? CreditLimitWarning = null);
