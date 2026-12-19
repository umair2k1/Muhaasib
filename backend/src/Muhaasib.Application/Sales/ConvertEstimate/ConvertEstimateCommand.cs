using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Sales.ConvertEstimate;

public record ConvertEstimateCommand(
    Guid EstimateId,
    IReadOnlyList<Checkout.CheckoutPayment> Payments,
    Guid? CreditLimitApprovalRequestId = null
) : IRequest<ConvertEstimateResult>, IRequiresPermission, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => "pos:checkout";
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"pos.estimate.convert:{EstimateId}";
    public bool IdempotencyRequired => true;
}

public record ConvertEstimateResult(
    Guid NewSaleId,
    string InvoiceNumber,
    decimal GrandTotal,
    decimal AmountPaid,
    decimal Balance,
    bool HasStockDiscrepancies = false,
    IReadOnlyList<Checkout.CheckoutStockDiscrepancyDto>? PendingStockDiscrepancies = null,
    Checkout.CreditLimitWarningDto? CreditLimitWarning = null);
