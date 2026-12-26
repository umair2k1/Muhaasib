using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers.AccountPayments.AllocateCustomerPayment;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Customers;

namespace Muhaasib.Application.Customers.AccountPayments.AllocateCustomerPaymentFifo;

public class AllocateCustomerPaymentFifoHandler
    : IRequestHandler<AllocateCustomerPaymentFifoCommand, AllocateCustomerPaymentResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly ICustomerLedgerService _ledgerService;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public AllocateCustomerPaymentFifoHandler(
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

    public async Task<AllocateCustomerPaymentResult> Handle(
        AllocateCustomerPaymentFifoCommand request,
        CancellationToken ct)
    {
        CustomerPaymentAllocationHelper.ValidateAttribution(_clientContext);
        await CustomerPaymentAllocationHelper.LoadCustomerOrThrowAsync(_db, _scope, request.CustomerId, ct);

        var payment = await CustomerPaymentAllocationHelper.LoadAccountPaymentOrThrowAsync(
            _db, _scope, request.CustomerId, request.PaymentId, ct);

        var allocatedMap = await CustomerPaymentAllocationHelper.GetAllocatedTotalsByPaymentIdsAsync(
            _db, _scope.TenantId, new[] { payment.Id }, ct);
        var alreadyAllocated = allocatedMap.GetValueOrDefault(payment.Id, 0m);
        var remainingUnallocated = Math.Max(0m, payment.Amount - alreadyAllocated);

        if (remainingUnallocated <= 0m)
        {
            var balance = await _ledgerService.GetConsolidatedBalanceAsync(request.CustomerId, ct);
            return new AllocateCustomerPaymentResult(null, payment.Id, 0m, 0m, balance, Array.Empty<CustomerPaymentAllocationDto>());
        }

        var openInvoices = await CustomerPaymentAllocationHelper.LoadOpenInvoicesForFifoAsync(
            _db, _scope, request.CustomerId, request.BranchId, ct);
        var openUdhaari = await CustomerPaymentAllocationHelper.LoadOpenUdhaariForFifoAsync(
            _db, _scope, request.CustomerId, request.BranchId, ct);
        var receivables = await CustomerPaymentAllocationHelper.BuildFifoReceivablesAsync(
            _db, _scope, openInvoices, openUdhaari, ct);

        var planned = CustomerPaymentFifoPlanner.PlanSinglePaymentForReceivables(
            new OpenPaymentForAllocation(payment.Id, payment.BranchId, payment.PaymentDate, payment.CreatedAt, remainingUnallocated),
            receivables);

        if (planned.Count == 0)
        {
            var balance = await _ledgerService.GetConsolidatedBalanceAsync(request.CustomerId, ct);
            return new AllocateCustomerPaymentResult(null, payment.Id, 0m, remainingUnallocated, balance, Array.Empty<CustomerPaymentAllocationDto>());
        }

        var batchId = Guid.NewGuid();
        var allocationDtos = await CustomerPaymentAllocationHelper.ApplyPlannedAllocationsAsync(
            _db,
            _scope,
            _ledgerService,
            _audit,
            _clock,
            _clientContext,
            _operationContext,
            request.CustomerId,
            batchId,
            CustomerPaymentAllocationType.Fifo,
            new Dictionary<Guid, CustomerAccountPayment> { [payment.Id] = payment },
            openInvoices.ToDictionary(s => s.Id),
            planned,
            request.Notes,
            request.IdempotencyKey,
            ct,
            openUdhaari.ToDictionary(x => x.Udhaari.Id, x => x.Udhaari));

        await _db.SaveChangesAsync(ct);

        var allocatedAmount = allocationDtos.Sum(a => a.Amount);
        var consolidatedBalance = await _ledgerService.GetConsolidatedBalanceAsync(request.CustomerId, ct);

        return new AllocateCustomerPaymentResult(
            batchId,
            payment.Id,
            allocatedAmount,
            remainingUnallocated - allocatedAmount,
            consolidatedBalance,
            allocationDtos);
    }
}
