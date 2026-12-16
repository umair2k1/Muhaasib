using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Sales.GetSaleById;
using Muhaasib.Application.Sales.RecordPayment;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales.ReconcilePayment;

/// <summary>
/// Atomically reconciles an uncertain bill-payment attempt against the idempotency store and
/// committed payment rows, writing an aborted tombstone when absent so a late original POST
/// cannot commit afterward.
/// </summary>
public class ReconcilePaymentHandler : IRequestHandler<ReconcilePaymentCommand, ReconcilePaymentResult>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IAppDbContext _db;
    private readonly IIdempotencyStore _idempotencyStore;

    public ReconcilePaymentHandler(IAppDbContext db, IIdempotencyStore idempotencyStore)
    {
        _db = db;
        _idempotencyStore = idempotencyStore;
    }

    public async Task<ReconcilePaymentResult> Handle(ReconcilePaymentCommand request, CancellationToken ct)
    {
        var rawOpId = string.IsNullOrWhiteSpace(request.OperationId) ? null : request.OperationId.Trim();
        if (rawOpId is not null && rawOpId.Length > 128)
        {
            throw new DomainValidationException(
                "invalid_operation_id",
                "OperationId must not exceed 128 characters.");
        }

        var rawFenceKey = !string.IsNullOrWhiteSpace(request.IdempotencyKey)
            ? request.IdempotencyKey.Trim()
            : rawOpId;
        if (string.IsNullOrWhiteSpace(rawFenceKey) || !Guid.TryParse(rawFenceKey, out _))
        {
            throw new DomainException("idempotency_key_invalid", "Idempotency key or operation ID must be a valid UUID.");
        }

        var saleExists = await _db.Set<Sale>()
            .AsNoTracking()
            .AnyAsync(s => s.Id == request.SaleId, ct);
        if (!saleExists)
        {
            throw new DomainValidationException("sale_not_found", $"Sale with id '{request.SaleId}' was not found.");
        }

        var fence = await _idempotencyStore.ReconcileOrAbortPaymentAsync(request.SaleId, rawFenceKey, ct);
        if (fence.Outcome == PaymentReconcileFenceOutcome.InProgress)
        {
            throw new DomainException(
                "idempotency_in_progress",
                "Original payment request is still in progress. Retry verification momentarily.");
        }

        var detail = await GetSaleByIdHandler.ReadDetailAsync(_db, request.SaleId, ct);
        var normalizedOpId = RequestAttribution.Normalize(rawOpId ?? rawFenceKey);
        var matchedPayment = detail.Payments.FirstOrDefault(
            p => string.Equals(p.OperationId, normalizedOpId, StringComparison.Ordinal));

        if (fence.Outcome == PaymentReconcileFenceOutcome.AlreadyCommitted || matchedPayment is not null)
        {
            RecordPaymentResult? storedResult = null;
            if (!string.IsNullOrWhiteSpace(fence.ResponseJson))
            {
                try
                {
                    storedResult = JsonSerializer.Deserialize<RecordPaymentResult>(fence.ResponseJson, JsonOptions);
                }
                catch (JsonException)
                {
                    storedResult = null;
                }
            }

            return new ReconcilePaymentResult(
                Status: ReconcilePaymentStatuses.Committed,
                Sale: detail,
                PaymentId: storedResult?.PaymentId ?? matchedPayment?.Id,
                NewAmountPaid: storedResult?.NewAmountPaid ?? detail.AmountPaid,
                NewBalance: storedResult?.NewBalance ?? detail.Balance);
        }

        return new ReconcilePaymentResult(
            Status: ReconcilePaymentStatuses.AbortedNotRecorded,
            Sale: detail);
    }
}
