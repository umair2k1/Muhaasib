using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.Wasooli.Reports.GetWasooliWorkerReport;

public record GetWasooliWorkerReportQuery(
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    Guid? WorkerUserId = null,
    Guid? BranchId = null) : IRequest<WasooliWorkerReportDto>, IRepeatableReadRequest, IRequiresAnyPermission
{
    private static readonly IReadOnlyList<string> AllowedPermissions =
        [PermissionCatalog.WasooliCollect, PermissionCatalog.WasooliManage];
    public IReadOnlyList<string> RequiredAnyPermissions => AllowedPermissions;
}

public class GetWasooliWorkerReportHandler
    : IRequestHandler<GetWasooliWorkerReportQuery, WasooliWorkerReportDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public GetWasooliWorkerReportHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task<WasooliWorkerReportDto> Handle(GetWasooliWorkerReportQuery request, CancellationToken ct)
    {
        var access = await WasooliHelper.LoadLiveAccessAsync(_db, _scope, ct);
        var isManager = WasooliHelper.HasManageAccess(access);

        Guid? effectiveWorkerId = request.WorkerUserId;
        if (!isManager)
        {
            if (request.WorkerUserId.HasValue && request.WorkerUserId.Value != _scope.UserId)
                throw new DomainException("forbidden", "Workers can only view their own wasooli report.");
            effectiveWorkerId = _scope.UserId;
        }

        // Collections in date/branch window
        var collectionsQuery = _db.Set<WasooliCollection>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.TenantId == _scope.TenantId);
        if (effectiveWorkerId.HasValue)
            collectionsQuery = collectionsQuery.Where(c => c.WorkerUserId == effectiveWorkerId.Value);
        if (request.BranchId.HasValue)
            collectionsQuery = collectionsQuery.Where(c => c.BranchId == request.BranchId.Value);
        if (request.FromDate.HasValue)
            collectionsQuery = collectionsQuery.Where(c => c.CollectionDate >= request.FromDate.Value);
        if (request.ToDate.HasValue)
            collectionsQuery = collectionsQuery.Where(c => c.CollectionDate <= request.ToDate.Value);

        var collections = await collectionsQuery
            .Select(c => new { c.WorkerUserId, c.Source, c.PaymentMode, c.Amount })
            .ToListAsync(ct);

        // Deposits in date/branch window (pending is always current live state)
        var depositsQuery = _db.Set<WasooliDeposit>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(d => d.TenantId == _scope.TenantId);
        if (effectiveWorkerId.HasValue)
            depositsQuery = depositsQuery.Where(d => d.WorkerUserId == effectiveWorkerId.Value);
        if (request.BranchId.HasValue)
            depositsQuery = depositsQuery.Where(d => d.BranchId == request.BranchId.Value);

        var allDeposits = await depositsQuery
            .Select(d => new { d.WorkerUserId, d.Status, d.DepositDate, d.DeclaredDepositAmount, d.VerifiedAmount, d.DiscrepancyAmount })
            .ToListAsync(ct);

        var depositsInRange = allDeposits
            .Where(d => (!request.FromDate.HasValue || d.DepositDate >= request.FromDate.Value)
                && (!request.ToDate.HasValue || d.DepositDate <= request.ToDate.Value))
            .ToList();

        // Live all-time worker cash-in-hand balances and date-window deltas from append-only ledger
        var ledgerQuery = _db.Set<WorkerCashLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId);
        if (effectiveWorkerId.HasValue)
            ledgerQuery = ledgerQuery.Where(e => e.WorkerUserId == effectiveWorkerId.Value);

        var cashInHandByWorker = await ledgerQuery
            .GroupBy(e => e.WorkerUserId)
            .Select(g => new { WorkerUserId = g.Key, Balance = g.Sum(x => x.Debit - x.Credit) })
            .ToDictionaryAsync(x => x.WorkerUserId, x => x.Balance, ct);

        var ledgerWindowQuery = ledgerQuery;
        if (request.BranchId.HasValue)
            ledgerWindowQuery = ledgerWindowQuery.Where(e => e.BranchId == request.BranchId.Value);
        if (request.FromDate.HasValue)
            ledgerWindowQuery = ledgerWindowQuery.Where(e => e.EntryDate >= request.FromDate.Value);
        if (request.ToDate.HasValue)
            ledgerWindowQuery = ledgerWindowQuery.Where(e => e.EntryDate <= request.ToDate.Value);

        var deltaByWorker = await ledgerWindowQuery
            .GroupBy(e => e.WorkerUserId)
            .Select(g => new { WorkerUserId = g.Key, Delta = g.Sum(x => x.Debit - x.Credit) })
            .ToDictionaryAsync(x => x.WorkerUserId, x => x.Delta, ct);

        // Assignments summary
        var assignmentsQuery = _db.Set<WasooliAssignment>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.TenantId == _scope.TenantId);
        if (effectiveWorkerId.HasValue)
            assignmentsQuery = assignmentsQuery.Where(a => a.WorkerUserId == effectiveWorkerId.Value);
        if (request.BranchId.HasValue)
            assignmentsQuery = assignmentsQuery.Where(a => a.BranchId == null || a.BranchId == request.BranchId.Value);

        var assignments = await assignmentsQuery
            .Select(a => new { a.Id, a.WorkerUserId, a.Status, a.TargetAmount })
            .ToListAsync(ct);

        var assignmentIds = assignments.Select(a => a.Id).ToList();
        var collectedByAssignment = assignmentIds.Count == 0
            ? new Dictionary<Guid, decimal>()
            : await _db.Set<WasooliCollection>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(c => c.TenantId == _scope.TenantId && c.AssignmentId != null && assignmentIds.Contains(c.AssignmentId.Value))
                .GroupBy(c => c.AssignmentId!.Value)
                .Select(g => new { AssignmentId = g.Key, Total = g.Sum(x => x.Amount) })
                .ToDictionaryAsync(x => x.AssignmentId, x => x.Total, ct);

        var workerIds = collections.Select(c => c.WorkerUserId)
            .Concat(allDeposits.Select(d => d.WorkerUserId))
            .Concat(cashInHandByWorker.Keys)
            .Concat(assignments.Select(a => a.WorkerUserId))
            .Distinct()
            .ToList();

        if (effectiveWorkerId.HasValue && !workerIds.Contains(effectiveWorkerId.Value))
            workerIds.Add(effectiveWorkerId.Value);

        var userNames = await WasooliHelper.LoadUserNamesAsync(_db, _scope.TenantId, workerIds, ct);

        var rows = new List<WasooliWorkerReportRowDto>(workerIds.Count);
        foreach (var wId in workerIds)
        {
            var wc = collections.Where(c => c.WorkerUserId == wId).ToList();
            var declaredCash = wc
                .Where(c => c.Source == WasooliCollectionSource.WorkerDeclared && string.Equals(c.PaymentMode, Domain.Sales.PaymentMode.Cash, StringComparison.OrdinalIgnoreCase))
                .Sum(c => c.Amount);
            var ownerDirectCash = wc
                .Where(c => c.Source == WasooliCollectionSource.OwnerDirectEntry && string.Equals(c.PaymentMode, Domain.Sales.PaymentMode.Cash, StringComparison.OrdinalIgnoreCase))
                .Sum(c => c.Amount);
            var totalCash = declaredCash + ownerDirectCash;
            var nonCash = wc
                .Where(c => !string.Equals(c.PaymentMode, Domain.Sales.PaymentMode.Cash, StringComparison.OrdinalIgnoreCase))
                .Sum(c => c.Amount);
            var totalRecorded = totalCash + nonCash;

            var wdRange = depositsInRange.Where(d => d.WorkerUserId == wId).ToList();
            var verifiedDeposited = wdRange
                .Where(d => d.Status == WasooliDepositStatus.Verified)
                .Sum(d => d.VerifiedAmount ?? 0m);
            var rejectedAmount = wdRange
                .Where(d => d.Status == WasooliDepositStatus.Rejected)
                .Sum(d => d.DeclaredDepositAmount);
            var shortfallDiscrepancy = wdRange
                .Where(d => d.Status == WasooliDepositStatus.Verified)
                .Sum(d => d.DiscrepancyAmount ?? 0m);
            var pendingAmount = allDeposits
                .Where(d => d.WorkerUserId == wId && d.Status == WasooliDepositStatus.PendingVerification)
                .Sum(d => d.DeclaredDepositAmount);

            var wa = assignments.Where(a => a.WorkerUserId == wId).ToList();
            var activeCount = wa.Count(a => a.Status == WasooliAssignmentStatus.Active);
            var completedCount = wa.Count(a => a.Status == WasooliAssignmentStatus.Completed);
            var totalTarget = wa.Where(a => a.Status != WasooliAssignmentStatus.Cancelled).Sum(a => a.TargetAmount ?? 0m);
            var collectedOnAssignments = wa.Sum(a => collectedByAssignment.GetValueOrDefault(a.Id, 0m));
            var cashInHandNow = cashInHandByWorker.GetValueOrDefault(wId, 0m);

            rows.Add(new WasooliWorkerReportRowDto(
                wId,
                userNames.GetValueOrDefault(wId, string.Empty),
                declaredCash,
                ownerDirectCash,
                totalCash,
                nonCash,
                totalRecorded,
                verifiedDeposited,
                pendingAmount,
                rejectedAmount,
                shortfallDiscrepancy,
                cashInHandNow,
                deltaByWorker.GetValueOrDefault(wId, 0m),
                activeCount,
                completedCount,
                totalTarget,
                collectedOnAssignments));
        }

        var orderedRows = rows
            .OrderByDescending(r => r.CashInHandAsOfNow)
            .ThenBy(r => r.WorkerDisplayName)
            .ThenBy(r => r.WorkerUserId)
            .ToList();

        return new WasooliWorkerReportDto(
            WasooliReportLabels.CollectionBasisLabel,
            WasooliReportLabels.Disclaimer,
            request.FromDate,
            request.ToDate,
            request.BranchId,
            orderedRows.Sum(r => r.DeclaredCashCollected),
            orderedRows.Sum(r => r.OwnerDirectCashCollected),
            orderedRows.Sum(r => r.NonCashCollected),
            orderedRows.Sum(r => r.TotalRecordedCollected),
            orderedRows.Sum(r => r.VerifiedCashDeposited),
            orderedRows.Sum(r => r.PendingDepositAmount),
            orderedRows.Sum(r => r.RejectedDepositAmount),
            orderedRows.Sum(r => r.DepositShortfallDiscrepancy),
            orderedRows.Sum(r => r.CashInHandAsOfNow),
            orderedRows);
    }
}
