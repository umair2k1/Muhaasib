using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.Wasooli.Deposits.GetWasooliDeposits;

public record GetWasooliDepositsQuery(
    Guid? WorkerUserId = null,
    Guid? BranchId = null,
    string? Status = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    int Page = 1,
    int PageSize = 50) : IRequest<PagedResult<WasooliDepositDto>>, IReadOnlyRequest, IRequiresAnyPermission
{
    private static readonly IReadOnlyList<string> AllowedPermissions =
        [PermissionCatalog.WasooliCollect, PermissionCatalog.WasooliManage];
    public IReadOnlyList<string> RequiredAnyPermissions => AllowedPermissions;
}

public class GetWasooliDepositsHandler : IRequestHandler<GetWasooliDepositsQuery, PagedResult<WasooliDepositDto>>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetWasooliDepositsHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<PagedResult<WasooliDepositDto>> Handle(GetWasooliDepositsQuery request, CancellationToken ct)
    {
        var access = await WasooliHelper.LoadLiveAccessAsync(_db, _scope, ct);
        var isManager = WasooliHelper.HasManageAccess(access);

        Guid? effectiveWorkerId = request.WorkerUserId;
        if (!isManager)
        {
            if (request.WorkerUserId.HasValue && request.WorkerUserId.Value != _scope.UserId)
                throw new DomainException("forbidden", "Workers can only view their own deposits.");
            effectiveWorkerId = _scope.UserId;
        }

        var query = _db.Set<WasooliDeposit>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(d => d.TenantId == _scope.TenantId);

        if (effectiveWorkerId.HasValue)
            query = query.Where(d => d.WorkerUserId == effectiveWorkerId.Value);
        if (request.BranchId.HasValue)
            query = query.Where(d => d.BranchId == request.BranchId.Value);
        if (request.FromDate.HasValue)
            query = query.Where(d => d.DepositDate >= request.FromDate.Value);
        if (request.ToDate.HasValue)
            query = query.Where(d => d.DepositDate <= request.ToDate.Value);
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            if (!WasooliDepositStatus.TryNormalize(request.Status, out var canonicalStatus))
                throw new DomainValidationException("invalid_wasooli_deposit_status", $"Unknown deposit status '{request.Status}'.");
            query = query.Where(d => d.Status == canonicalStatus);
        }

        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 200);

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(d => d.Status == WasooliDepositStatus.PendingVerification)
            .ThenByDescending(d => d.DepositDate)
            .ThenByDescending(d => d.SubmittedAt)
            .Skip((int)Math.Min((long)(page - 1) * pageSize, int.MaxValue))
            .Take(pageSize)
            .ToListAsync(ct);

        if (rows.Count == 0)
            return new PagedResult<WasooliDepositDto>(Array.Empty<WasooliDepositDto>(), total, page, pageSize);

        var userNames = await WasooliHelper.LoadUserNamesAsync(
            _db, _scope.TenantId,
            rows.SelectMany(d => new[] { d.WorkerUserId, d.SubmittedByUserId, d.VerifiedByUserId ?? Guid.Empty }), ct);
        var branchNames = await WasooliHelper.LoadBranchNamesAsync(
            _db, _scope.TenantId, rows.Select(d => d.BranchId), ct);

        var workerIds = rows.Select(d => d.WorkerUserId).Distinct().ToList();
        var cashByWorker = await _db.Set<WorkerCashLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId && workerIds.Contains(e.WorkerUserId))
            .GroupBy(e => e.WorkerUserId)
            .Select(g => new { WorkerUserId = g.Key, Balance = g.Sum(x => x.Debit - x.Credit) })
            .ToDictionaryAsync(x => x.WorkerUserId, x => x.Balance, ct);

        var items = rows
            .Select(d => WasooliHelper.MapDepositDto(d, userNames, branchNames, cashByWorker.GetValueOrDefault(d.WorkerUserId, 0m)))
            .ToList();

        return new PagedResult<WasooliDepositDto>(items, total, page, pageSize);
    }
}
