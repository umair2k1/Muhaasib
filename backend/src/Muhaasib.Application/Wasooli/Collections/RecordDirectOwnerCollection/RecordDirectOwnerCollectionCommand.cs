using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.Wasooli.Collections.RecordDirectOwnerCollection;

/// <summary>
/// Direct owner entry when a worker hands over cash physically (or reports a collection) without
/// having entered it in the app (requirements §10.3).
/// </summary>
public record RecordDirectOwnerCollectionCommand(
    Guid WorkerUserId,
    Guid CustomerId,
    decimal Amount,
    string PaymentMode,
    Guid? BranchId = null,
    Guid? AssignmentId = null,
    bool DepositImmediately = true,
    string? Reference = null,
    string? Notes = null)
    : IRequest<WasooliCollectionDto>, IRequiresOwner, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => Domain.Identity.PermissionCatalog.WasooliManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "wasooli.collections.direct_entry";
    public bool IdempotencyRequired => true;
}

public class RecordDirectOwnerCollectionValidator : AbstractValidator<RecordDirectOwnerCollectionCommand>
{
    public RecordDirectOwnerCollectionValidator()
    {
        RuleFor(x => x.WorkerUserId).NotEmpty();
        RuleFor(x => x.CustomerId).NotEmpty();
        RuleFor(x => x.Amount).GreaterThan(0m);
        RuleFor(x => x.PaymentMode).NotEmpty();
        RuleFor(x => x.BranchId).NotEqual(Guid.Empty).When(x => x.BranchId.HasValue);
        RuleFor(x => x.AssignmentId).NotEqual(Guid.Empty).When(x => x.AssignmentId.HasValue);
        RuleFor(x => x.Reference).MaximumLength(WasooliCollection.MaxReferenceLength);
        RuleFor(x => x.Notes).MaximumLength(WasooliCollection.MaxNotesLength);
    }
}

public class RecordDirectOwnerCollectionHandler
    : IRequestHandler<RecordDirectOwnerCollectionCommand, WasooliCollectionDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly ICustomerLedgerService _customerLedger;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public RecordDirectOwnerCollectionHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        ICustomerLedgerService customerLedger,
        IAuditWriter audit,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _customerLedger = customerLedger;
        _audit = audit;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<WasooliCollectionDto> Handle(RecordDirectOwnerCollectionCommand request, CancellationToken ct)
    {
        WasooliHelper.ValidateDeviceAttribution(_scope, _clientContext);

        var normalizedMode = CustomerAccountPayment.ValidatePaymentMode(request.PaymentMode);
        var isCash = string.Equals(normalizedMode, Domain.Sales.PaymentMode.Cash, StringComparison.OrdinalIgnoreCase);
        var depositImmediately = isCash && request.DepositImmediately;

        var worker = await WasooliHelper.LoadTenantUserOrThrowAsync(
            _db, _scope.TenantId, request.WorkerUserId, "invalid_worker_user_id", "Worker user", ct);

        var branchId = request.BranchId ?? _branchContext.CurrentBranchId
            ?? throw new DomainValidationException("branch_context_required", "A branch is required to record a direct collection.");
        var branch = await WasooliHelper.LoadTenantBranchOrThrowAsync(
            _db, _scope.TenantId, branchId, requireActive: true, requireCashBalance: depositImmediately, ct);

        var customer = await _db.Set<Customer>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.TenantId == _scope.TenantId && c.Id == request.CustomerId, ct)
            ?? throw new DomainValidationException("customer_not_found", $"Customer '{request.CustomerId}' was not found.");

        Guid? resolvedAssignmentId = null;
        if (request.AssignmentId.HasValue)
        {
            var assignment = await _db.Set<WasooliAssignment>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.Id == request.AssignmentId.Value, ct)
                ?? throw new DomainValidationException("wasooli_assignment_not_found", $"Wasooli assignment '{request.AssignmentId.Value}' was not found.");

            if (assignment.Status != WasooliAssignmentStatus.Active)
                throw new DomainValidationException("wasooli_assignment_not_active", $"Assignment is in status '{assignment.Status}'.");
            if (assignment.CustomerId != request.CustomerId || assignment.WorkerUserId != request.WorkerUserId)
                throw new DomainValidationException("wasooli_assignment_required", "Assignment does not match the specified worker and customer.");
            if (assignment.BranchId.HasValue && assignment.BranchId.Value != branchId)
                throw new DomainValidationException("wasooli_assignment_required", "Collection branch does not match the assignment's branch.");

            resolvedAssignmentId = assignment.Id;
        }
        else
        {
            resolvedAssignmentId = await _db.Set<WasooliAssignment>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(a => a.TenantId == _scope.TenantId
                    && a.WorkerUserId == request.WorkerUserId
                    && a.CustomerId == request.CustomerId
                    && a.Status == WasooliAssignmentStatus.Active
                    && (a.BranchId == null || a.BranchId == branchId))
                .OrderByDescending(a => a.BranchId == branchId)
                .Select(a => (Guid?)a.Id)
                .FirstOrDefaultAsync(ct);
        }

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var idempotencyKey = RequestAttribution.Normalize(request.IdempotencyKey);
        var operationId = RequestAttribution.Normalize(
            RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey);

        var now = _clock.UtcNow;
        var businessDate = _clock.BusinessDate;

        await Muhaasib.Application.Cash.DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, branch.Id, businessDate, ct);

        var payment = CustomerAccountPayment.Create(
            _scope.TenantId,
            customer.Id,
            branch.Id,
            request.Amount,
            normalizedMode,
            businessDate,
            _scope.UserId,
            request.Reference,
            request.Notes,
            now,
            deviceId,
            operationId,
            idempotencyKey);

        await _db.Set<CustomerAccountPayment>().AddAsync(payment, ct);
        await _customerLedger.RecordAccountPaymentCreditAsync(
            customer.Id, payment.Id, payment.Amount, branch.Id, businessDate, now, ct);

        var collection = WasooliCollection.Create(
            _scope.TenantId,
            payment.Id,
            resolvedAssignmentId,
            customer.Id,
            branch.Id,
            worker.Id,
            _scope.UserId,
            WasooliCollectionSource.OwnerDirectEntry,
            payment.Amount,
            normalizedMode,
            businessDate,
            now,
            request.Reference,
            request.Notes,
            deviceId,
            operationId,
            idempotencyKey);

        await _db.Set<WasooliCollection>().AddAsync(collection, ct);

        Guid? directDepositId = null;
        if (isCash)
        {
            await _db.Set<WorkerCashLedgerEntry>().AddAsync(
                WorkerCashLedgerEntry.CreateDebit(
                    _scope.TenantId,
                    worker.Id,
                    branch.Id,
                    WorkerCashLedgerEntryType.OwnerDirectEntryIn,
                    collection.Amount,
                    businessDate,
                    collection.Id,
                    _scope.UserId,
                    now,
                    deviceId,
                    operationId),
                ct);

            if (depositImmediately)
            {
                var deposit = WasooliDeposit.CreateDirectEntryVerified(
                    _scope.TenantId,
                    worker.Id,
                    branch.Id,
                    collection.Amount,
                    businessDate,
                    _scope.UserId,
                    now,
                    request.Notes,
                    deviceId,
                    operationId,
                    idempotencyKey);
                await _db.Set<WasooliDeposit>().AddAsync(deposit, ct);
                directDepositId = deposit.Id;

                await _db.Set<WorkerCashLedgerEntry>().AddAsync(
                    WorkerCashLedgerEntry.CreateCredit(
                        _scope.TenantId,
                        worker.Id,
                        branch.Id,
                        WorkerCashLedgerEntryType.OwnerDirectDepositOut,
                        collection.Amount,
                        businessDate,
                        deposit.Id,
                        _scope.UserId,
                        now,
                        deviceId,
                        operationId),
                    ct);
            }
        }

        await _audit.WriteAsync(
            branch.Id,
            "wasooli.owner_direct_collection_recorded",
            "WasooliCollection",
            collection.Id.ToString(),
            new
            {
                collection.CustomerId,
                collection.WorkerUserId,
                enteredByUserId = _scope.UserId,
                collection.AssignmentId,
                collection.CustomerAccountPaymentId,
                collection.Amount,
                collection.PaymentMode,
                depositImmediately,
                directDepositId,
                deviceId,
                operationId
            },
            ct);

        await _db.SaveChangesAsync(ct);

        var userNames = await WasooliHelper.LoadUserNamesAsync(_db, _scope.TenantId, new[] { worker.Id, _scope.UserId }, ct);
        var cashInHandAfter = await WasooliHelper.GetWorkerCashInHandAsync(_db, _scope.TenantId, worker.Id, ct);
        var customerBalanceAfter = await _customerLedger.GetConsolidatedBalanceAsync(customer.Id, ct);

        return new WasooliCollectionDto(
            collection.Id,
            collection.CustomerAccountPaymentId,
            collection.AssignmentId,
            collection.CustomerId,
            customer.Name,
            collection.BranchId,
            branch.Name,
            collection.WorkerUserId,
            userNames.GetValueOrDefault(worker.Id, string.Empty),
            collection.EnteredByUserId,
            userNames.GetValueOrDefault(_scope.UserId, string.Empty),
            collection.Source,
            collection.Amount,
            collection.PaymentMode,
            collection.IsCash,
            collection.CollectionDate,
            collection.Reference,
            collection.Notes,
            collection.DeviceId,
            collection.OperationId,
            collection.CreatedAt,
            cashInHandAfter,
            customerBalanceAfter,
            directDepositId);
    }
}
