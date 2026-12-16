using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Sales.GetSaleById;

namespace Muhaasib.Application.Sales.ReconcilePayment;

public static class ReconcilePaymentStatuses
{
    public const string Committed = "Committed";
    public const string AbortedNotRecorded = "AbortedNotRecorded";
}

public record ReconcilePaymentCommand(
    Guid SaleId,
    string? OperationId = null,
    string? IdempotencyKey = null
) : IRequest<ReconcilePaymentResult>, IRequiresPermission, IReadCommittedWriteRequest
{
    public string RequiredPermission => "pos:checkout";
}

public record ReconcilePaymentResult(
    string Status,
    SaleDetailDto Sale,
    Guid? PaymentId = null,
    decimal? NewAmountPaid = null,
    decimal? NewBalance = null);
