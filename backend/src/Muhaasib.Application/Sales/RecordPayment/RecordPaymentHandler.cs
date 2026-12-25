using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;

namespace Muhaasib.Application.Sales.RecordPayment;

public class RecordPaymentHandler : IRequestHandler<RecordPaymentCommand, RecordPaymentResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly ICustomerLedgerService _ledgerService;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public RecordPaymentHandler(
        IAppDbContext db,
        IAccessScope scope,
        ICustomerLedgerService ledgerService,
        IAuditWriter audit,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _ledgerService = ledgerService;
        _audit = audit;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<RecordPaymentResult> Handle(RecordPaymentCommand request, CancellationToken ct)
    {
        if (_clientContext?.HasOversizedOperationId == true)
        {
            throw new DomainValidationException(
                "invalid_operation_id",
                $"X-Operation-Id must not exceed {RequestAttribution.MaxAttributionLength} characters.");
        }

        var sale = await _db.Set<Sale>().FirstOrDefaultAsync(s => s.Id == request.SaleId, ct)
            ?? throw new DomainValidationException("sale_not_found", "Sale not found.");

        if (sale.Status != SaleStatus.Active)
        {
            throw new DomainValidationException("sale_not_active", "Cannot record a payment against a non-active sale.");
        }

        var balance = Math.Max(0m, sale.GrandTotal - sale.AmountPaid - sale.ExchangeCreditApplied);
        if (request.Amount > balance)
        {
            throw new DomainValidationException(
                "payment_exceeds_balance",
                $"Payment of {request.Amount:F2} exceeds remaining balance of {balance:F2}.");
        }

        var paymentDate = _clock.BusinessDate;
        await Muhaasib.Application.Cash.DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, sale.BranchId, paymentDate, ct);
        await Muhaasib.Application.Cash.CashHelper.ValidateOptionalPaymentAccountAsync(
            _db, _scope.TenantId, request.PaymentAccountId, request.PaymentMode, sale.BranchId, ct);
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var idempotencyKey = RequestAttribution.Normalize(request.IdempotencyKey);
        var operationId = RequestAttribution.Normalize(
            RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey);
        if (operationId is not null || idempotencyKey is not null)
        {
            if (operationId is not null)
            {
                var scope = $"sales.payment:{sale.Id}";
                var abortedByOp = await _db.Set<Muhaasib.Domain.Platform.IdempotencyRecord>()
                    .AsNoTracking()
                    .AnyAsync(r => r.TenantId == _scope.TenantId
                        && r.UserId == _scope.UserId
                        && r.Endpoint == scope
                        && r.RequestHash == "__ABORTED__"
                        && r.OperationId == operationId, ct);
                if (abortedByOp)
                {
                    throw new DomainException(
                        "idempotency_key_reuse",
                        "This payment operation was previously aborted during reconciliation and cannot be recorded.");
                }
            }

            var alreadyRecorded = await _db.Set<CustomerPayment>()
                .AsNoTracking()
                .AnyAsync(p => p.SaleId == sale.Id && (
                    (operationId != null && p.OperationId == operationId) ||
                    (idempotencyKey != null && p.ReceivedBy == _scope.UserId && p.IdempotencyKey == idempotencyKey)), ct);
            if (alreadyRecorded)
            {
                throw new DomainValidationException(
                    "duplicate_payment_operation",
                    "This payment operation has already been recorded for this sale. Refresh sale details to view current balance.");
            }
        }
        var payment = CustomerPayment.Create(
            _scope.TenantId,
            sale.Id,
            request.Amount,
            request.PaymentMode,
            paymentDate,
            _scope.UserId,
            _clock.UtcNow,
            deviceId,
            operationId,
            idempotencyKey,
            request.PaymentAccountId);

        await _db.Set<CustomerPayment>().AddAsync(payment, ct);
        await Muhaasib.Application.Cash.CashHelper.RecordPaymentAccountEntryAsync(
            _db, _scope.TenantId, payment.PaymentAccountId, sale.BranchId,
            isInflow: true, payment.Amount, paymentDate,
            "CustomerPayment", payment.Id.ToString(), $"Payment on {sale.InvoiceNumber}",
            _scope.UserId, deviceId, operationId, payment.CreatedAt, ct);

        sale.ApplyPayment(request.Amount);

        if (sale.CustomerId is not null &&
            InvoiceType.IsCompletedSale(sale.InvoiceType))
        {
            await _ledgerService.RecordPaymentCreditAsync(
                sale.CustomerId.Value,
                sale.Id,
                request.Amount,
                sale.BranchId,
                paymentDate,
                ct);
        }

        await _audit.WriteAsync(
            sale.BranchId,
            "sale.payment_recorded",
            "Sale",
            sale.Id.ToString(),
            new { request.Amount, request.PaymentMode },
            ct);

        await _db.SaveChangesAsync(ct);

        return new RecordPaymentResult(payment.Id, sale.AmountPaid, Math.Max(0m, sale.GrandTotal - sale.AmountPaid - sale.ExchangeCreditApplied));
    }
}
