using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Customers;

namespace Muhaasib.Application.Customers.AccountPayments.AllocateAllCustomerPaymentsFifo;

public class AllocateAllCustomerPaymentsFifoHandler
    : IRequestHandler<AllocateAllCustomerPaymentsFifoCommand, AllocateAllCustomerPaymentsFifoResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly ICustomerLedgerService _ledgerService;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public AllocateAllCustomerPaymentsFifoHandler(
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

    public async Task<AllocateAllCustomerPaymentsFifoResult> Handle(
        AllocateAllCustomerPaymentsFifoCommand request,
        CancellationToken ct)
    {
        CustomerPaymentAllocationHelper.ValidateAttribution(_clientContext);
        await CustomerPaymentAllocationHelper.LoadCustomerOrThrowAsync(_db, _scope, request.CustomerId, ct);

        var paymentsQuery = _db.Set<CustomerAccountPayment>()
            .Where(p => p.TenantId == _scope.TenantId && p.CustomerId == request.CustomerId);

        if (request.SourceBranchId.HasValue)
        {
            CustomerPaymentAllocationHelper.EnsureBranchAccessible(
                _scope, request.SourceBranchId.Value, "You do not have access to the specified source branch.");
            paymentsQuery = paymentsQuery.Where(p => p.BranchId == request.SourceBranchId.Value);
        }
        else if (!_scope.AllBranches)
        {
            paymentsQuery = paymentsQuery.Where(p => _scope.BranchIds.Contains(p.BranchId));
        }

        var payments = await paymentsQuery
            .OrderBy(p => p.PaymentDate)
            .ThenBy(p => p.CreatedAt)
            .ThenBy(p => p.Id)
            .ToListAsync(ct);

        var allocatedMap = await CustomerPaymentAllocationHelper.GetAllocatedTotalsByPaymentIdsAsync(
            _db, _scope.TenantId, payments.Select(p => p.Id).ToList(), ct);

        var openPayments = payments
            .Select(p => new
            {
                Entity = p,
                Remaining = Math.Max(0m, p.Amount - allocatedMap.GetValueOrDefault(p.Id, 0m))
            })
            .Where(x => x.Remaining > 0m)
            .ToList();

        var totalUnallocatedBefore = openPayments.Sum(x => x.Remaining);
        if (openPayments.Count == 0)
        {
            var balance = await _ledgerService.GetConsolidatedBalanceAsync(request.CustomerId, ct);
            return new AllocateAllCustomerPaymentsFifoResult(null, 0m, 0m, balance, Array.Empty<CustomerPaymentAllocationDto>());
        }

        var openInvoices = await CustomerPaymentAllocationHelper.LoadOpenInvoicesForFifoAsync(
            _db, _scope, request.CustomerId, request.TargetBranchId, ct);
        var openUdhaari = await CustomerPaymentAllocationHelper.LoadOpenUdhaariForFifoAsync(
            _db, _scope, request.CustomerId, request.TargetBranchId, ct);
        var receivables = await CustomerPaymentAllocationHelper.BuildFifoReceivablesAsync(
            _db, _scope, openInvoices, openUdhaari, ct);

        var planned = CustomerPaymentFifoPlanner.PlanMultiplePaymentsForReceivables(
            openPayments.Select(x => new OpenPaymentForAllocation(
                x.Entity.Id, x.Entity.BranchId, x.Entity.PaymentDate, x.Entity.CreatedAt, x.Remaining)),
            receivables);

        if (planned.Count == 0)
        {
            var balance = await _ledgerService.GetConsolidatedBalanceAsync(request.CustomerId, ct);
            return new AllocateAllCustomerPaymentsFifoResult(null, 0m, totalUnallocatedBefore, balance, Array.Empty<CustomerPaymentAllocationDto>());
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
            openPayments.ToDictionary(x => x.Entity.Id, x => x.Entity),
            openInvoices.ToDictionary(s => s.Id),
            planned,
            request.Notes,
            request.IdempotencyKey,
            ct,
            openUdhaari.ToDictionary(x => x.Udhaari.Id, x => x.Udhaari));

        await _db.SaveChangesAsync(ct);

        var totalAllocated = allocationDtos.Sum(a => a.Amount);
        var consolidatedBalance = await _ledgerService.GetConsolidatedBalanceAsync(request.CustomerId, ct);

        return new AllocateAllCustomerPaymentsFifoResult(
            batchId,
            totalAllocated,
            totalUnallocatedBefore - totalAllocated,
            consolidatedBalance,
            allocationDtos);
    }
}
