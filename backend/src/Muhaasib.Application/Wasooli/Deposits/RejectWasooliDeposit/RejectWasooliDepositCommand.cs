using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.Wasooli.Deposits.RejectWasooliDeposit;

public record RejectWasooliDepositCommand(
    Guid DepositId,
    string Reason,
    uint? ExpectedRowVersion = null)
    : IRequest<WasooliDepositDto>, IRequiresPermission, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.WasooliManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"wasooli.deposits.reject:{DepositId}";
    public bool IdempotencyRequired => true;
}

public class RejectWasooliDepositValidator : AbstractValidator<RejectWasooliDepositCommand>
{
    public RejectWasooliDepositValidator()
    {
        RuleFor(x => x.DepositId).NotEmpty();
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(WasooliDeposit.MaxNotesLength);
    }
}

public class RejectWasooliDepositHandler
    : IRequestHandler<RejectWasooliDepositCommand, WasooliDepositDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IAuditWriter _audit;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;

    public RejectWasooliDepositHandler(
        IAppDbContext db,
        IAccessScope scope,
        IAuditWriter audit,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null)
    {
        _db = db;
        _scope = scope;
        _audit = audit;
        _clock = clock;
        _clientContext = clientContext;
    }

    public async Task<WasooliDepositDto> Handle(RejectWasooliDepositCommand request, CancellationToken ct)
    {
        WasooliHelper.ValidateDeviceAttribution(_scope, _clientContext);
        await WasooliHelper.EnsureManageAccessAsync(
            _db, _scope, "You do not have permission to reject wasooli cash deposits.", ct);

        var deposit = await _db.Set<WasooliDeposit>()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(d => d.TenantId == _scope.TenantId && d.Id == request.DepositId, ct)
            ?? throw new DomainValidationException("wasooli_deposit_not_found", $"Wasooli deposit '{request.DepositId}' was not found.");

        await WasooliHelper.EnsureCanManageBranchAsync(
            _db, _scope, deposit.BranchId,
            "You do not have permission to reject deposits for this shop branch.", ct);

        if (request.ExpectedRowVersion.HasValue && deposit.RowVersion != request.ExpectedRowVersion.Value)
            throw new DomainValidationException("wasooli_deposit_stale_state", "Deposit was modified by another request. Reload and retry.");

        deposit.Reject(_scope.UserId, _clock.UtcNow, request.Reason);

        await _audit.WriteAsync(
            deposit.BranchId,
            "wasooli.deposit_rejected",
            "WasooliDeposit",
            deposit.Id.ToString(),
            new { deposit.WorkerUserId, deposit.DeclaredDepositAmount, deposit.VerificationNotes },
            ct);

        await _db.SaveChangesAsync(ct);

        var userNames = await WasooliHelper.LoadUserNamesAsync(
            _db, _scope.TenantId, new[] { deposit.WorkerUserId, deposit.SubmittedByUserId, _scope.UserId }, ct);
        var branchNames = await WasooliHelper.LoadBranchNamesAsync(_db, _scope.TenantId, new[] { deposit.BranchId }, ct);
        var cashInHand = await WasooliHelper.GetWorkerCashInHandAsync(_db, _scope.TenantId, deposit.WorkerUserId, ct);

        return WasooliHelper.MapDepositDto(deposit, userNames, branchNames, cashInHand);
    }
}
