using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Customers.AccountPayments.RecordCustomerAccountPayment;

public class RecordCustomerAccountPaymentHandler
    : IRequestHandler<RecordCustomerAccountPaymentCommand, RecordCustomerAccountPaymentResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly ICustomerLedgerService _ledgerService;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public RecordCustomerAccountPaymentHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        ICustomerLedgerService ledgerService,
        IAuditWriter audit,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _ledgerService = ledgerService;
        _audit = audit;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<RecordCustomerAccountPaymentResult> Handle(
        RecordCustomerAccountPaymentCommand request,
        CancellationToken ct)
    {
        CustomerPaymentAllocationHelper.ValidateAttribution(_clientContext);

        if (request.AutoAllocateFifo && request.Allocations is { Count: > 0 })
        {
            throw new DomainValidationException(
                "allocation_mode_conflict",
                "Specify either manual Allocations or AutoAllocateFifo, not both.");
        }

        await CustomerPaymentAllocationHelper.LoadCustomerOrThrowAsync(_db, _scope, request.CustomerId, ct);

        var branchId = request.BranchId ?? _branchContext.CurrentBranchId
            ?? throw new DomainValidationException("branch_context_required", "A receiving branch is required to record a customer payment.");

        var branchExists = await _db.Set<Branch>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(b => b.TenantId == _scope.TenantId && b.Id == branchId, ct);
        if (!branchExists)
        {
            throw new DomainValidationException("branch_not_found", $"Branch '{branchId}' was not found.");
        }

        CustomerPaymentAllocationHelper.EnsureBranchAccessible(
            _scope, branchId, "You do not have access to record payments for the specified branch.");

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var idempotencyKey = RequestAttribution.Normalize(request.IdempotencyKey);
        var operationId = RequestAttribution.Normalize(
            RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey);

        if (operationId is not null || idempotencyKey is not null)
        {
            var duplicate = await _db.Set<CustomerAccountPayment>()
                .AsNoTracking()
                .AnyAsync(p => p.CustomerId == request.CustomerId && (
                    (operationId != null && p.OperationId == operationId) ||
                    (idempotencyKey != null && p.ReceivedBy == _scope.UserId && p.IdempotencyKey == idempotencyKey)), ct);
            if (duplicate)
            {
                throw new DomainValidationException(
                    "duplicate_payment_operation",
                    "This payment operation has already been recorded for this customer.");
            }
        }

        var paymentDate = _clock.BusinessDate;
        var now = _clock.UtcNow;

        await Muhaasib.Application.Cash.DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, branchId, paymentDate, ct);
        await Muhaasib.Application.Cash.CashHelper.ValidateOptionalPaymentAccountAsync(
            _db, _scope.TenantId, request.PaymentAccountId, request.PaymentMode, branchId, ct);

        var payment = CustomerAccountPayment.Create(
            _scope.TenantId,
            request.CustomerId,
            branchId,
            request.Amount,
            request.PaymentMode,
            paymentDate,
            _scope.UserId,
            request.Reference,
            request.Notes,
            now,
            deviceId,
            operationId,
            idempotencyKey,
            request.PaymentAccountId);

        await _db.Set<CustomerAccountPayment>().AddAsync(payment, ct);
        await Muhaasib.Application.Cash.CashHelper.RecordPaymentAccountEntryAsync(
            _db, _scope.TenantId, payment.PaymentAccountId, payment.BranchId,
            isInflow: true, payment.Amount, paymentDate,
            "CustomerAccountPayment", payment.Id.ToString(), payment.Notes ?? payment.Reference,
            _scope.UserId, deviceId, operationId, now, ct);

        // Immediately reduce consolidated and receiving-shop ledger balance without touching other shops.
        await _ledgerService.RecordAccountPaymentCreditAsync(
            request.CustomerId,
            payment.Id,
            payment.Amount,
            payment.BranchId,
            paymentDate,
            now,
            ct);

        await _audit.WriteAsync(
            payment.BranchId,
            "customer.account_payment_recorded",
            "CustomerAccountPayment",
            payment.Id.ToString(),
            new
            {
                request.CustomerId,
                payment.BranchId,
                payment.Amount,
                payment.PaymentMode,
                payment.Reference,
                hasInitialManualAllocations = request.Allocations is { Count: > 0 },
                request.AutoAllocateFifo
            },
            ct);

        Guid? batchId = null;
        IReadOnlyList<CustomerPaymentAllocationDto> allocationDtos = Array.Empty<CustomerPaymentAllocationDto>();

        if (request.Allocations is { Count: > 0 })
        {
            var (planned, salesById, udhaariById) = await CustomerPaymentAllocationHelper.ValidateAndBuildManualPlanAsync(
                _db,
                _scope,
                request.CustomerId,
                payment,
                payment.Amount,
                request.Allocations,
                ct);

            batchId = Guid.NewGuid();
            allocationDtos = await CustomerPaymentAllocationHelper.ApplyPlannedAllocationsAsync(
                _db,
                _scope,
                _ledgerService,
                _audit,
                _clock,
                _clientContext,
                _operationContext,
                request.CustomerId,
                batchId.Value,
                CustomerPaymentAllocationType.Manual,
                new Dictionary<Guid, CustomerAccountPayment> { [payment.Id] = payment },
                salesById,
                planned,
                request.Notes,
                idempotencyKey,
                ct,
                udhaariById);
        }
        else if (request.AutoAllocateFifo)
        {
            var openInvoices = await CustomerPaymentAllocationHelper.LoadOpenInvoicesForFifoAsync(
                _db, _scope, request.CustomerId, request.FifoBranchId, ct);
            var openUdhaari = await CustomerPaymentAllocationHelper.LoadOpenUdhaariForFifoAsync(
                _db, _scope, request.CustomerId, request.FifoBranchId, ct);
            var receivables = await CustomerPaymentAllocationHelper.BuildFifoReceivablesAsync(
                _db, _scope, openInvoices, openUdhaari, ct);

            var planned = CustomerPaymentFifoPlanner.PlanSinglePaymentForReceivables(
                new OpenPaymentForAllocation(payment.Id, payment.BranchId, payment.PaymentDate, payment.CreatedAt, payment.Amount),
                receivables);

            if (planned.Count > 0)
            {
                batchId = Guid.NewGuid();
                allocationDtos = await CustomerPaymentAllocationHelper.ApplyPlannedAllocationsAsync(
                    _db,
                    _scope,
                    _ledgerService,
                    _audit,
                    _clock,
                    _clientContext,
                    _operationContext,
                    request.CustomerId,
                    batchId.Value,
                    CustomerPaymentAllocationType.Fifo,
                    new Dictionary<Guid, CustomerAccountPayment> { [payment.Id] = payment },
                    openInvoices.ToDictionary(s => s.Id),
                    planned,
                    request.Notes,
                    idempotencyKey,
                    ct,
                    openUdhaari.ToDictionary(x => x.Udhaari.Id, x => x.Udhaari));
            }
        }

        await _db.SaveChangesAsync(ct);

        var allocatedAmount = allocationDtos.Sum(a => a.Amount);
        var consolidatedBalance = await _ledgerService.GetConsolidatedBalanceAsync(request.CustomerId, ct);

        return new RecordCustomerAccountPaymentResult(
            payment.Id,
            payment.CustomerId,
            payment.BranchId,
            payment.Amount,
            allocatedAmount,
            payment.Amount - allocatedAmount,
            consolidatedBalance,
            batchId,
            allocationDtos);
    }
}
