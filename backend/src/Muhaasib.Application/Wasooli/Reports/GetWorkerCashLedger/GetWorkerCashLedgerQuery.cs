using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.Wasooli.Reports.GetWorkerCashLedger;

public record GetWorkerCashLedgerQuery(
    Guid? WorkerUserId = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null)
    : IRequest<WorkerCashLedgerResultDto>, IRepeatableReadRequest, IRequiresAnyPermission
{
    private static readonly IReadOnlyList<string> AllowedPermissions =
        [PermissionCatalog.WasooliCollect, PermissionCatalog.WasooliManage];
    public IReadOnlyList<string> RequiredAnyPermissions => AllowedPermissions;
}

public class GetWorkerCashLedgerHandler : IRequestHandler<GetWorkerCashLedgerQuery, WorkerCashLedgerResultDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetWorkerCashLedgerHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<WorkerCashLedgerResultDto> Handle(GetWorkerCashLedgerQuery request, CancellationToken ct)
    {
        var access = await WasooliHelper.LoadLiveAccessAsync(_db, _scope, ct);
        var isManager = WasooliHelper.HasManageAccess(access);

        var targetWorkerId = request.WorkerUserId ?? _scope.UserId;
        if (!isManager && targetWorkerId != _scope.UserId)
            throw new DomainException("forbidden", "Workers can only view their own cash-in-hand ledger.");

        var worker = await WasooliHelper.LoadTenantUserOrThrowAsync(
            _db, _scope.TenantId, targetWorkerId, "invalid_worker_user_id", "Worker user", ct);

        var allRows = await _db.Set<WorkerCashLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId && e.WorkerUserId == targetWorkerId)
            .OrderBy(e => e.EntryDate)
            .ThenBy(e => e.Id)
            .ToListAsync(ct);

        var branchNames = await WasooliHelper.LoadBranchNamesAsync(
            _db, _scope.TenantId, allRows.Select(e => e.BranchId), ct);
        var userNames = await WasooliHelper.LoadUserNamesAsync(
            _db, _scope.TenantId, allRows.Select(e => e.RecordedByUserId), ct);

        var running = 0m;
        var filteredEntries = new List<WorkerCashLedgerEntryDto>();
        foreach (var e in allRows)
        {
            running += e.Debit - e.Credit;
            if (request.FromDate.HasValue && e.EntryDate < request.FromDate.Value) continue;
            if (request.ToDate.HasValue && e.EntryDate > request.ToDate.Value) continue;

            filteredEntries.Add(new WorkerCashLedgerEntryDto(
                e.Id,
                e.WorkerUserId,
                e.BranchId,
                branchNames.GetValueOrDefault(e.BranchId, string.Empty),
                e.EntryType,
                e.Debit,
                e.Credit,
                running,
                e.EntryDate,
                e.CollectionId,
                e.DepositId,
                e.RefId,
                e.RecordedByUserId,
                userNames.GetValueOrDefault(e.RecordedByUserId, string.Empty),
                e.DeviceId,
                e.OperationId,
                e.CreatedAt));
        }

        var pending = await WasooliHelper.GetWorkerPendingDepositAmountAsync(_db, _scope.TenantId, targetWorkerId, ct);
        return new WorkerCashLedgerResultDto(
            worker.Id,
            worker.DisplayName,
            running,
            pending,
            Math.Max(0m, running - pending),
            filteredEntries);
    }
}
