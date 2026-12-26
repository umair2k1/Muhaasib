using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Customers;

namespace Muhaasib.Application.Customers.AccountPayments.AllocateCustomerPayment;

public class AllocateCustomerPaymentHandler
    : IRequestHandler<AllocateCustomerPaymentCommand, AllocateCustomerPaymentResult>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly ICustomerLedgerService _ledgerService;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public AllocateCustomerPaymentHandler(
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
        AllocateCustomerPaymentCommand request,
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

        var (planned, salesById, udhaariById) = await CustomerPaymentAllocationHelper.ValidateAndBuildManualPlanAsync(
            _db, _scope, request.CustomerId, payment, remainingUnallocated, request.Allocations, ct);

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
            CustomerPaymentAllocationType.Manual,
            new Dictionary<Guid, CustomerAccountPayment> { [payment.Id] = payment },
            salesById,
            planned,
            request.Notes,
            request.IdempotencyKey,
            ct,
            udhaariById);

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
