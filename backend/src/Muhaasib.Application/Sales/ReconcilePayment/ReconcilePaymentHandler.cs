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
    private readonly IAccessScope _scope;
    private readonly IIdempotencyStore _idempotencyStore;

    public ReconcilePaymentHandler(IAppDbContext db, IAccessScope scope, IIdempotencyStore idempotencyStore)
    {
        _db = db;
        _scope = scope;
        _idempotencyStore = idempotencyStore;
    }

    public async Task<ReconcilePaymentResult> Handle(ReconcilePaymentCommand request, CancellationToken ct)
    {
        var rawOpId = string.IsNullOrWhiteSpace(request.OperationId) ? null : request.OperationId.Trim();
        if (rawOpId is not null && rawOpId.Length > RequestAttribution.MaxAttributionLength)
        {
            throw new DomainValidationException(
                "invalid_operation_id",
                $"OperationId must not exceed {RequestAttribution.MaxAttributionLength} characters.");
        }

        var rawIdemKey = string.IsNullOrWhiteSpace(request.IdempotencyKey) ? null : request.IdempotencyKey.Trim();
        var rawFenceKey = rawIdemKey ?? rawOpId;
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

        var fence = await _idempotencyStore.ReconcileOrAbortPaymentAsync(request.SaleId, rawFenceKey, ct, rawOpId);
        if (fence.Outcome == PaymentReconcileFenceOutcome.InProgress)
        {
            throw new DomainException(
                "idempotency_in_progress",
                "Original payment request is still in progress. Retry verification momentarily.");
        }

        var normalizedOpId = RequestAttribution.Normalize(rawOpId);
        var normalizedFenceKey = RequestAttribution.Normalize(rawFenceKey)!;
        var detail = await GetSaleByIdHandler.ReadDetailAsync(_db, request.SaleId, ct);

        if (fence.Outcome == PaymentReconcileFenceOutcome.AlreadyCommitted)
        {
            if (normalizedOpId is not null
                && fence.OperationId is not null
                && !string.Equals(fence.OperationId, normalizedOpId, StringComparison.Ordinal))
            {
                throw new DomainValidationException(
                    "reconcile_identifier_mismatch",
                    "Supplied OperationId does not match the recorded operation for this IdempotencyKey.");
            }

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
                PaymentId: storedResult?.PaymentId,
                NewAmountPaid: storedResult?.NewAmountPaid ?? detail.AmountPaid,
                NewBalance: storedResult?.NewBalance ?? detail.Balance);
        }

        // Post-purge fallback: bind strictly to the authenticated operator's payment and fenced key.
        var keyMatched = await _db.Set<CustomerPayment>()
            .AsNoTracking()
            .Where(p => p.SaleId == request.SaleId
                && p.ReceivedBy == _scope.UserId
                && p.IdempotencyKey == normalizedFenceKey)
            .Select(p => new { p.Id, p.OperationId })
            .FirstOrDefaultAsync(ct);

        if (keyMatched is not null)
        {
            if (normalizedOpId is not null
                && !string.Equals(keyMatched.OperationId, normalizedOpId, StringComparison.Ordinal))
            {
                throw new DomainValidationException(
                    "reconcile_identifier_mismatch",
                    "Supplied OperationId does not match the recorded operation for this IdempotencyKey.");
            }

            return new ReconcilePaymentResult(
                Status: ReconcilePaymentStatuses.Committed,
                Sale: detail,
                PaymentId: keyMatched.Id,
                NewAmountPaid: detail.AmountPaid,
                NewBalance: detail.Balance);
        }

        // Pre-migration legacy rows have IdempotencyKey == null; never infer OperationId from a key-only request.
        if (normalizedOpId is not null
            && (rawIdemKey is null || string.Equals(rawIdemKey, rawOpId, StringComparison.Ordinal)))
        {
            var legacyMatchedId = await _db.Set<CustomerPayment>()
                .AsNoTracking()
                .Where(p => p.SaleId == request.SaleId
                    && p.ReceivedBy == _scope.UserId
                    && p.IdempotencyKey == null
                    && p.OperationId == normalizedOpId)
                .Select(p => (Guid?)p.Id)
                .FirstOrDefaultAsync(ct);

            if (legacyMatchedId is not null)
            {
                return new ReconcilePaymentResult(
                    Status: ReconcilePaymentStatuses.Committed,
                    Sale: detail,
                    PaymentId: legacyMatchedId,
                    NewAmountPaid: detail.AmountPaid,
                    NewBalance: detail.Balance);
            }
        }

        return new ReconcilePaymentResult(
            Status: ReconcilePaymentStatuses.AbortedNotRecorded,
            Sale: detail);
    }
}
