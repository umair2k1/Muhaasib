using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Application.Suppliers.RecordTransaction;

public class RecordSupplierTransactionHandler : IRequestHandler<RecordSupplierTransactionCommand, Guid>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly ISupplierLedgerService _ledgerService;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public RecordSupplierTransactionHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        ISupplierLedgerService ledgerService,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _ledgerService = ledgerService;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<Guid> Handle(RecordSupplierTransactionCommand request, CancellationToken ct)
    {
        var supplierExists = await _db.Set<Supplier>()
            .AnyAsync(s => s.Id == request.SupplierId, ct);
        if (!supplierExists)
        {
            throw new DomainException("supplier_not_found", $"Supplier '{request.SupplierId}' was not found.");
        }

        var txnDate = request.TxnDate == default ? _clock.BusinessDate : request.TxnDate;
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext);

        var transaction = SupplierTransaction.Create(
            _scope.TenantId,
            request.SupplierId,
            _branchContext.CurrentBranchId,
            request.Type,
            request.Amount,
            request.PaymentMode,
            request.ReferenceNo,
            txnDate,
            request.Notes,
            _scope.UserId,
            deviceId: deviceId,
            operationId: operationId,
            paymentAccountId: request.PaymentAccountId);

        await _db.Set<SupplierTransaction>().AddAsync(transaction, ct);

        switch (request.Type)
        {
            case SupplierTransactionType.Bill:
                await _ledgerService.RecordBillAsync(
                    request.SupplierId,
                    request.Amount,
                    _branchContext.CurrentBranchId,
                    txnDate,
                    request.ReferenceNo ?? transaction.Id.ToString(),
                    ct);
                break;
            case SupplierTransactionType.Payment:
                await _ledgerService.RecordPaymentAsync(
                    request.SupplierId,
                    request.Amount,
                    _branchContext.CurrentBranchId,
                    txnDate,
                    request.ReferenceNo ?? transaction.Id.ToString(),
                    ct);
                break;
            case SupplierTransactionType.OpeningBalance:
                await _ledgerService.RecordOpeningBalanceAsync(
                    request.SupplierId,
                    request.Amount,
                    txnDate,
                    ct);
                break;
            default:
                throw new DomainValidationException("invalid_transaction_type", $"Unknown transaction type '{request.Type}'.");
        }

        await _db.SaveChangesAsync(ct);

        return transaction.Id;
    }
}
