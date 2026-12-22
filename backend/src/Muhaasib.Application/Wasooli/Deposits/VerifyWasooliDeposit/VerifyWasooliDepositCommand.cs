using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.Wasooli.Deposits.VerifyWasooliDeposit;

public record VerifyWasooliDepositCommand(
    Guid DepositId,
    decimal VerifiedAmount,
    string? Notes = null,
    uint? ExpectedRowVersion = null)
    : IRequest<WasooliDepositDto>, IRequiresPermission, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.WasooliManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"wasooli.deposits.verify:{DepositId}";
    public bool IdempotencyRequired => true;
}

public class VerifyWasooliDepositValidator : AbstractValidator<VerifyWasooliDepositCommand>
{
    public VerifyWasooliDepositValidator()
    {
        RuleFor(x => x.DepositId).NotEmpty();
        RuleFor(x => x.VerifiedAmount).GreaterThan(0m);
        RuleFor(x => x.Notes).MaximumLength(WasooliDeposit.MaxNotesLength);
    }
}

public class VerifyWasooliDepositHandler
    : IRequestHandler<VerifyWasooliDepositCommand, WasooliDepositDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IOperationContext? _operationContext;

    public VerifyWasooliDepositHandler(
        IAppDbContext db,
        IAccessScope scope,
        IAuditWriter audit,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _scope = scope;
        _audit = audit;
        _clock = clock;
        _clientContext = clientContext;
        _operationContext = operationContext;
    }

    public async Task<WasooliDepositDto> Handle(VerifyWasooliDepositCommand request, CancellationToken ct)
    {
        WasooliHelper.ValidateDeviceAttribution(_scope, _clientContext);
        await WasooliHelper.EnsureManageAccessAsync(
            _db, _scope, "You do not have permission to verify wasooli cash deposits.", ct);

        var deposit = await _db.Set<WasooliDeposit>()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(d => d.TenantId == _scope.TenantId && d.Id == request.DepositId, ct)
            ?? throw new DomainValidationException("wasooli_deposit_not_found", $"Wasooli deposit '{request.DepositId}' was not found.");

        await WasooliHelper.EnsureCanManageBranchAsync(
            _db, _scope, deposit.BranchId,
            "You do not have permission to verify deposits for this shop branch.", ct);

        if (request.ExpectedRowVersion.HasValue && deposit.RowVersion != request.ExpectedRowVersion.Value)
            throw new DomainValidationException("wasooli_deposit_stale_state", "Deposit was modified by another request. Reload and retry.");

        // Ensure shop still accepts cash balance postings.
        var branch = await WasooliHelper.LoadTenantBranchOrThrowAsync(
            _db, _scope.TenantId, deposit.BranchId, requireActive: false, requireCashBalance: true, ct);

        var cashInHandBefore = await WasooliHelper.GetWorkerCashInHandAsync(_db, _scope.TenantId, deposit.WorkerUserId, ct);
        if (request.VerifiedAmount > cashInHandBefore)
        {
            throw new DomainValidationException(
                "insufficient_worker_cash_in_hand",
                $"Verified amount ({request.VerifiedAmount:F2}) exceeds worker cash-in-hand ({cashInHandBefore:F2}).");
        }

        var now = _clock.UtcNow;
        var businessDate = _clock.BusinessDate;
        await Muhaasib.Application.Cash.DailyCashCloseGuard.EnsureDayOpenAsync(_db, _scope.TenantId, deposit.BranchId, businessDate, ct);
        deposit.Verify(_scope.UserId, request.VerifiedAmount, now, request.Notes);

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.Normalize(
            RequestAttribution.ResolveOperationId(_operationContext, _clientContext) ?? request.IdempotencyKey);

        await _db.Set<WorkerCashLedgerEntry>().AddAsync(
            WorkerCashLedgerEntry.CreateCredit(
                _scope.TenantId,
                deposit.WorkerUserId,
                deposit.BranchId,
                WorkerCashLedgerEntryType.DepositVerified,
                deposit.VerifiedAmount!.Value,
                businessDate,
                deposit.Id,
                _scope.UserId,
                now,
                deviceId,
                operationId),
            ct);

        await _audit.WriteAsync(
            deposit.BranchId,
            "wasooli.deposit_verified",
            "WasooliDeposit",
            deposit.Id.ToString(),
            new
            {
                deposit.WorkerUserId,
                deposit.DeclaredDepositAmount,
                deposit.VerifiedAmount,
                deposit.DiscrepancyAmount,
                deposit.VerificationNotes,
                deviceId,
                operationId
            },
            ct);

        await _db.SaveChangesAsync(ct);

        var userNames = await WasooliHelper.LoadUserNamesAsync(
            _db, _scope.TenantId, new[] { deposit.WorkerUserId, deposit.SubmittedByUserId, _scope.UserId }, ct);
        var branchNames = new Dictionary<Guid, string> { [branch.Id] = branch.Name };
        var cashInHandAfter = cashInHandBefore - deposit.VerifiedAmount.Value;

        return WasooliHelper.MapDepositDto(deposit, userNames, branchNames, cashInHandAfter);
    }
}
