using FluentValidation;
using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.Wasooli.Deposits.SubmitWasooliDeposit;

public record SubmitWasooliDepositCommand(
    decimal DeclaredDepositAmount,
    Guid? BranchId = null,
    Guid? WorkerUserId = null,
    string? Notes = null)
    : IRequest<WasooliDepositDto>, IRequiresAnyPermission, ISerializableRequest, IIdempotentRequest
{
    private static readonly IReadOnlyList<string> AllowedPermissions =
        [PermissionCatalog.WasooliCollect, PermissionCatalog.WasooliManage];
    public IReadOnlyList<string> RequiredAnyPermissions => AllowedPermissions;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "wasooli.deposits.submit";
    public bool IdempotencyRequired => true;
}

public class SubmitWasooliDepositValidator : AbstractValidator<SubmitWasooliDepositCommand>
{
    public SubmitWasooliDepositValidator()
    {
        RuleFor(x => x.DeclaredDepositAmount).GreaterThan(0m);
        RuleFor(x => x.BranchId).NotEqual(Guid.Empty).When(x => x.BranchId.HasValue);
        RuleFor(x => x.WorkerUserId).NotEqual(Guid.Empty).When(x => x.WorkerUserId.HasValue);
        RuleFor(x => x.Notes).MaximumLength(WasooliDeposit.MaxNotesLength);
    }
}

public class SubmitWasooliDepositHandler
    : IRequestHandler<SubmitWasooliDepositCommand, WasooliDepositDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public SubmitWasooliDepositHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IAuditWriter audit,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _audit = audit;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<WasooliDepositDto> Handle(SubmitWasooliDepositCommand request, CancellationToken ct)
    {
        WasooliHelper.ValidateDeviceAttribution(_scope, _clientContext);

        var access = await WasooliHelper.LoadLiveAccessAsync(_db, _scope, ct);
        var isManager = WasooliHelper.HasManageAccess(access);
        if (!isManager && !WasooliHelper.HasCollectAccess(access))
            throw new DomainException("forbidden", "You do not have permission to submit wasooli cash deposits.");

        var workerUserId = request.WorkerUserId ?? _scope.UserId;
        if (!isManager && workerUserId != _scope.UserId)
            throw new DomainException("forbidden", "Workers can only submit cash deposits for themselves.");

        if (workerUserId != _scope.UserId)
        {
            await WasooliHelper.LoadTenantUserOrThrowAsync(
                _db, _scope.TenantId, workerUserId, "invalid_worker_user_id", "Worker user", ct);
        }

        var branchId = request.BranchId ?? _branchContext.CurrentBranchId
            ?? throw new DomainValidationException("branch_context_required", "A shop branch is required to submit a cash deposit.");
        var branch = await WasooliHelper.LoadTenantBranchOrThrowAsync(
            _db, _scope.TenantId, branchId, requireActive: true, requireCashBalance: true, ct);

        var cashInHand = await WasooliHelper.GetWorkerCashInHandAsync(_db, _scope.TenantId, workerUserId, ct);
        var pendingDeposits = await WasooliHelper.GetWorkerPendingDepositAmountAsync(_db, _scope.TenantId, workerUserId, ct);
        var available = cashInHand - pendingDeposits;

        if (request.DeclaredDepositAmount > available)
        {
            throw new DomainValidationException(
                "insufficient_worker_cash_in_hand",
                $"Declared deposit ({request.DeclaredDepositAmount:F2}) exceeds available worker cash-in-hand ({Math.Max(0m, available):F2}) after pending deposits ({pendingDeposits:F2}).");
        }

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var idempotencyKey = RequestAttribution.Normalize(request.IdempotencyKey);
        var operationId = RequestAttribution.Normalize(
            RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey);

        var deposit = WasooliDeposit.Submit(
            _scope.TenantId,
            workerUserId,
            branch.Id,
            request.DeclaredDepositAmount,
            _clock.BusinessDate,
            _scope.UserId,
            _clock.UtcNow,
            request.Notes,
            deviceId,
            operationId,
            idempotencyKey);

        await _db.Set<WasooliDeposit>().AddAsync(deposit, ct);

        await _audit.WriteAsync(
            branch.Id,
            "wasooli.deposit_submitted",
            "WasooliDeposit",
            deposit.Id.ToString(),
            new { deposit.WorkerUserId, deposit.BranchId, deposit.DeclaredDepositAmount, deviceId, operationId },
            ct);

        await _db.SaveChangesAsync(ct);

        var userNames = await WasooliHelper.LoadUserNamesAsync(_db, _scope.TenantId, new[] { workerUserId, _scope.UserId }, ct);
        var branchNames = new Dictionary<Guid, string> { [branch.Id] = branch.Name };
        return WasooliHelper.MapDepositDto(deposit, userNames, branchNames, cashInHand);
    }
}
