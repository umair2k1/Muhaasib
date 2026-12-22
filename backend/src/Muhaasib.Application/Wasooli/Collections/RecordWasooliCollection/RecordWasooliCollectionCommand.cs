using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.Wasooli.Collections.RecordWasooliCollection;

public record RecordWasooliCollectionCommand(
    Guid CustomerId,
    decimal Amount,
    string PaymentMode,
    Guid? BranchId = null,
    Guid? AssignmentId = null,
    string? Reference = null,
    string? Notes = null)
    : IRequest<WasooliCollectionDto>, IRequiresAnyPermission, ISerializableRequest, IIdempotentRequest
{
    private static readonly IReadOnlyList<string> AllowedPermissions =
        [PermissionCatalog.WasooliCollect, PermissionCatalog.WasooliManage];
    public IReadOnlyList<string> RequiredAnyPermissions => AllowedPermissions;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "wasooli.collections.record";
    public bool IdempotencyRequired => true;
}

public class RecordWasooliCollectionValidator : AbstractValidator<RecordWasooliCollectionCommand>
{
    public RecordWasooliCollectionValidator()
    {
        RuleFor(x => x.CustomerId).NotEmpty();
        RuleFor(x => x.Amount).GreaterThan(0m);
        RuleFor(x => x.PaymentMode).NotEmpty();
        RuleFor(x => x.BranchId).NotEqual(Guid.Empty).When(x => x.BranchId.HasValue);
        RuleFor(x => x.AssignmentId).NotEqual(Guid.Empty).When(x => x.AssignmentId.HasValue);
        RuleFor(x => x.Reference).MaximumLength(WasooliCollection.MaxReferenceLength);
        RuleFor(x => x.Notes).MaximumLength(WasooliCollection.MaxNotesLength);
    }
}

public class RecordWasooliCollectionHandler
    : IRequestHandler<RecordWasooliCollectionCommand, WasooliCollectionDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly ICustomerLedgerService _customerLedger;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public RecordWasooliCollectionHandler(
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

    public async Task<WasooliCollectionDto> Handle(RecordWasooliCollectionCommand request, CancellationToken ct)
    {
        WasooliHelper.ValidateDeviceAttribution(_scope, _clientContext);

        var access = await WasooliHelper.LoadLiveAccessAsync(_db, _scope, ct);
        var isManager = WasooliHelper.HasManageAccess(access);
        if (!isManager && !WasooliHelper.HasCollectAccess(access))
            throw new DomainException("forbidden", "You do not have permission to record wasooli collections.");

        var normalizedMode = CustomerAccountPayment.ValidatePaymentMode(request.PaymentMode);

        var branchId = request.BranchId ?? _branchContext.CurrentBranchId
            ?? throw new DomainValidationException("branch_context_required", "A branch is required to record a collection.");
        var branch = await WasooliHelper.LoadTenantBranchOrThrowAsync(
            _db, _scope.TenantId, branchId, requireActive: true, requireCashBalance: false, ct);

        var customer = await _db.Set<Customer>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.TenantId == _scope.TenantId && c.Id == request.CustomerId, ct)
            ?? throw new DomainValidationException("customer_not_found", $"Customer '{request.CustomerId}' was not found.");

        var workerUserId = _scope.UserId;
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
            if (assignment.CustomerId != request.CustomerId)
                throw new DomainValidationException("wasooli_assignment_required", "Assignment does not match the specified customer.");
            if (assignment.WorkerUserId != workerUserId)
                throw new DomainException("forbidden", "You can only declare collections against your own assignment.");
            if (assignment.BranchId.HasValue && assignment.BranchId.Value != branchId)
                throw new DomainValidationException("wasooli_assignment_required", "Collection branch does not match the assignment's branch.");

            resolvedAssignmentId = assignment.Id;
        }
        else
        {
            var matchingAssignmentId = await _db.Set<WasooliAssignment>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(a => a.TenantId == _scope.TenantId
                    && a.WorkerUserId == workerUserId
                    && a.CustomerId == request.CustomerId
                    && a.Status == WasooliAssignmentStatus.Active
                    && (a.BranchId == null || a.BranchId == branchId))
                .OrderByDescending(a => a.BranchId == branchId)
                .Select(a => (Guid?)a.Id)
                .FirstOrDefaultAsync(ct);

            if (!matchingAssignmentId.HasValue && !isManager)
                throw new DomainException("forbidden", "Customer is not actively assigned to you for collection.");

            resolvedAssignmentId = matchingAssignmentId;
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
            workerUserId,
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
            workerUserId,
            _scope.UserId,
            WasooliCollectionSource.WorkerDeclared,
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

        if (collection.IsCash)
        {
            var cashEntry = WorkerCashLedgerEntry.CreateDebit(
                _scope.TenantId,
                workerUserId,
                branch.Id,
                WorkerCashLedgerEntryType.CollectionDeclared,
                collection.Amount,
                businessDate,
                collection.Id,
                _scope.UserId,
                now,
                deviceId,
                operationId);
            await _db.Set<WorkerCashLedgerEntry>().AddAsync(cashEntry, ct);
        }

        await _audit.WriteAsync(
            branch.Id,
            "wasooli.collection_declared",
            "WasooliCollection",
            collection.Id.ToString(),
            new
            {
                collection.CustomerId,
                collection.WorkerUserId,
                collection.AssignmentId,
                collection.CustomerAccountPaymentId,
                collection.Amount,
                collection.PaymentMode,
                affectsWorkerCashInHand = collection.IsCash,
                deviceId,
                operationId
            },
            ct);

        await _db.SaveChangesAsync(ct);

        var workerNames = await WasooliHelper.LoadUserNamesAsync(_db, _scope.TenantId, new[] { workerUserId }, ct);
        var cashInHandAfter = await WasooliHelper.GetWorkerCashInHandAsync(_db, _scope.TenantId, workerUserId, ct);
        var customerBalanceAfter = await _customerLedger.GetConsolidatedBalanceAsync(customer.Id, ct);

        var workerName = workerNames.GetValueOrDefault(workerUserId, string.Empty);
        return new WasooliCollectionDto(
            collection.Id,
            collection.CustomerAccountPaymentId,
            collection.AssignmentId,
            collection.CustomerId,
            customer.Name,
            collection.BranchId,
            branch.Name,
            collection.WorkerUserId,
            workerName,
            collection.EnteredByUserId,
            workerName,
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
            customerBalanceAfter);
    }
}
