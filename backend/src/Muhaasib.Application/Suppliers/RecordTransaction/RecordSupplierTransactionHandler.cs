using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Approvals;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Purchasing;
using Muhaasib.Domain.Suppliers;

namespace Muhaasib.Application.Suppliers.RecordTransaction;

public class RecordSupplierTransactionHandler : IRequestHandler<RecordSupplierTransactionCommand, Guid>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly ISupplierLedgerService _ledgerService;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public RecordSupplierTransactionHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        ISupplierLedgerService ledgerService,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _ledgerService = ledgerService;
        _clock = clock;
        _audit = audit;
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
        if (_branchContext.CurrentBranchId.HasValue)
        {
            await Muhaasib.Application.Cash.DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, _branchContext.CurrentBranchId.Value, txnDate, ct);
        }
        await Muhaasib.Application.Cash.CashHelper.ValidateOptionalPaymentAccountAsync(
            _db, _scope.TenantId, request.PaymentAccountId, request.PaymentMode, _branchContext.CurrentBranchId, ct);
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(_operationContext, _clientContext);
        var normalizedAmount = Money.Round2(request.Amount);

        ApprovedThresholdCheckResult? approvedCheck = null;
        if (string.Equals(request.Type, SupplierTransactionType.Payment, StringComparison.Ordinal))
        {
            approvedCheck = await ApprovalThresholdHelper.EnsureThresholdSatisfiedAsync(
                _db,
                _scope,
                ApprovalOperationTypes.SupplierPaymentThreshold,
                normalizedAmount,
                _branchContext.CurrentBranchId,
                expectedEntityType: "Supplier",
                expectedEntityId: request.SupplierId.ToString(),
                request.ApprovalRequestId,
                isAlreadyUsedAsync: async approvalId =>
                    await _db.Set<SupplierTransaction>()
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .AnyAsync(t => t.TenantId == _scope.TenantId && t.ApprovalRequestId == approvalId, ct)
                    || await _db.Set<PurchaseInvoice>()
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .AnyAsync(pi => pi.TenantId == _scope.TenantId && pi.SupplierPaymentApprovalRequestId == approvalId, ct)
                    || await _db.Set<Purchase>()
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .AnyAsync(p => p.TenantId == _scope.TenantId && p.SupplierPaymentApprovalRequestId == approvalId, ct),
                requiredErrorCode: "supplier_payment_approval_required",
                alreadyUsedErrorCode: "supplier_payment_approval_already_used",
                ct);
        }

        var transaction = SupplierTransaction.Create(
            _scope.TenantId,
            request.SupplierId,
            _branchContext.CurrentBranchId,
            request.Type,
            normalizedAmount,
            request.PaymentMode,
            request.ReferenceNo,
            txnDate,
            request.Notes,
            _scope.UserId,
            deviceId: deviceId,
            operationId: operationId,
            paymentAccountId: request.PaymentAccountId,
            approvalRequestId: approvedCheck?.Approval.Id);

        await _db.Set<SupplierTransaction>().AddAsync(transaction, ct);

        switch (request.Type)
        {
            case SupplierTransactionType.Bill:
                await _ledgerService.RecordBillAsync(
                    request.SupplierId,
                    normalizedAmount,
                    _branchContext.CurrentBranchId,
                    txnDate,
                    transaction.Id.ToString(),
                    ct);
                break;
            case SupplierTransactionType.Payment:
                await _ledgerService.RecordPaymentAsync(
                    request.SupplierId,
                    normalizedAmount,
                    _branchContext.CurrentBranchId,
                    txnDate,
                    transaction.Id.ToString(),
                    ct);
                await Muhaasib.Application.Cash.CashHelper.RecordPaymentAccountEntryAsync(
                    _db, _scope.TenantId, transaction.PaymentAccountId, _branchContext.CurrentBranchId,
                    isInflow: false, normalizedAmount, txnDate,
                    "SupplierPayment", transaction.Id.ToString(), transaction.Notes ?? transaction.ReferenceNo,
                    _scope.UserId, deviceId, operationId, transaction.CreatedAt, ct);
                break;
            case SupplierTransactionType.OpeningBalance:
                await _ledgerService.RecordOpeningBalanceAsync(
                    request.SupplierId,
                    normalizedAmount,
                    txnDate,
                    ct);
                break;
            default:
                throw new DomainValidationException("invalid_transaction_type", $"Unknown transaction type '{request.Type}'.");
        }

        if (approvedCheck is not null)
        {
            await _audit.WriteAsync(
                branchId: _branchContext.CurrentBranchId,
                action: "supplier_payment.threshold_approval_used",
                entityType: "SupplierTransaction",
                entityId: transaction.Id.ToString(),
                changes: ApprovalThresholdHelper.BuildApprovalAuditPayload("SupplierTransaction", transaction.Id, transaction.Amount, approvedCheck),
                ct: ct);
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ApprovalThresholdHelper.IsUniqueViolationFor(ex, "ux_supplier_transactions_approval_request_id"))
        {
            throw new DomainValidationException(
                "supplier_payment_approval_already_used",
                "This SupplierPaymentThreshold approval request has already been used.");
        }

        return transaction.Id;
    }
}
