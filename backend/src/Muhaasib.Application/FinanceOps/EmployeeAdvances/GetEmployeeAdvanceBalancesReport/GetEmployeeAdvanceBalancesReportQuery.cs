using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.FinanceOps;

namespace Muhaasib.Application.FinanceOps.EmployeeAdvances.GetEmployeeAdvanceBalancesReport;

public record GetEmployeeAdvanceBalancesReportQuery(
    DateOnly? AsOfDate = null,
    Guid? BranchId = null,
    Guid? EmployeeUserId = null,
    bool IncludeSettled = true) : IRequest<EmployeeAdvanceBalancesReportDto>, IRequiresOwner;

public class GetEmployeeAdvanceBalancesReportHandler
    : IRequestHandler<GetEmployeeAdvanceBalancesReportQuery, EmployeeAdvanceBalancesReportDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;

    public GetEmployeeAdvanceBalancesReportHandler(IAppDbContext db, IAccessScope scope, IBusinessClock clock)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
    }

    public async Task<EmployeeAdvanceBalancesReportDto> Handle(
        GetEmployeeAdvanceBalancesReportQuery request,
        CancellationToken ct)
    {
        var advancesQuery = _db.Set<EmployeeAdvance>()
            .AsNoTracking()
            .Where(a => a.TenantId == _scope.TenantId);

        if (!request.AsOfDate.HasValue)
            advancesQuery = advancesQuery.Where(a => a.Status != EmployeeAdvanceStatus.Cancelled);

        if (request.EmployeeUserId.HasValue)
            advancesQuery = advancesQuery.Where(a => a.EmployeeUserId == request.EmployeeUserId.Value);

        if (request.BranchId.HasValue)
            advancesQuery = advancesQuery.Where(a => a.BranchId == request.BranchId.Value);

        if (request.AsOfDate.HasValue)
        {
            var asOf = request.AsOfDate.Value;
            advancesQuery = advancesQuery.Where(a =>
                a.AdvanceDate <= asOf
                || _db.Set<EmployeeAdvanceLedgerEntry>()
                    .IgnoreQueryFilters()
                    .Any(e => e.TenantId == _scope.TenantId && e.AdvanceId == a.Id && e.EntryDate <= asOf));
        }

        var advances = await advancesQuery
            .OrderBy(a => a.EmployeeUserId)
            .ThenBy(a => a.AdvanceDate)
            .ThenBy(a => a.CreatedAt)
            .ThenBy(a => a.Id)
            .ToListAsync(ct);

        var advanceIds = advances.Select(a => a.Id).ToList();
        var entriesQuery = _db.Set<EmployeeAdvanceLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == _scope.TenantId && advanceIds.Contains(e.AdvanceId));

        if (request.AsOfDate.HasValue)
            entriesQuery = entriesQuery.Where(e => e.EntryDate <= request.AsOfDate.Value);

        var entries = advanceIds.Count == 0
            ? []
            : await entriesQuery
                .Select(e => new { e.Id, e.AdvanceId, e.EntryType, e.Debit, e.Credit, e.ReversedEntryId })
                .ToListAsync(ct);

        var entriesByAdvance = entries
            .GroupBy(e => e.AdvanceId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var totalsByAdvance = entriesByAdvance
            .ToDictionary(
                kv => kv.Key,
                kv => EmployeeAdvanceHelper.ComputeTotalsFromEntries(
                    kv.Value.Select(e => (e.Id, e.EntryType, e.Debit, e.Credit, e.ReversedEntryId))));

        var userNames = await EmployeeAdvanceHelper.LoadUserNamesAsync(
            _db, _scope.TenantId, advances.Select(a => a.EmployeeUserId), ct);
        var branchNames = await EmployeeAdvanceHelper.LoadBranchNamesAsync(
            _db, _scope.TenantId, advances.Where(a => a.BranchId.HasValue).Select(a => a.BranchId!.Value), ct);

        var employeeRows = new List<EmployeeAdvanceBalanceRowDto>();
        decimal grandApprovedAwaiting = 0m;
        decimal grandDisbursed = 0m;
        decimal grandCashRepaid = 0m;
        decimal grandSalaryDeducted = 0m;
        decimal grandOutstanding = 0m;
        int grandActiveCount = 0;

        foreach (var group in advances.GroupBy(a => a.EmployeeUserId))
        {
            var loanSummaries = new List<EmployeeAdvanceLoanSummaryDto>();
            int activeCount = 0;
            int settledCount = 0;
            int awaitingCount = 0;
            decimal empDisbursed = 0m;
            decimal empCashRepaid = 0m;
            decimal empSalaryDeducted = 0m;
            decimal empOutstanding = 0m;

            foreach (var a in group)
            {
                var advEntries = entriesByAdvance.GetValueOrDefault(a.Id);
                var t = totalsByAdvance.GetValueOrDefault(a.Id, new AdvanceLedgerTotals(0m, 0m, 0m, 0m));

                var effectiveStatus = a.Status;
                if (request.AsOfDate.HasValue)
                {
                    var asOf = request.AsOfDate.Value;
                    var hasDisbursementReversal = advEntries?.Any(e => e.EntryType == EmployeeAdvanceLedgerEntryType.DisbursementReversal) == true;
                    if (hasDisbursementReversal)
                        continue;

                    if ((advEntries is null || advEntries.Count == 0)
                        && a.Status == EmployeeAdvanceStatus.Cancelled
                        && a.CancelledAt.HasValue
                        && DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(a.CancelledAt.Value, _clock.BusinessTimeZone).DateTime) <= asOf)
                    {
                        continue;
                    }

                    if (t.NetDisbursed == 0m && t.Outstanding == 0m)
                        effectiveStatus = EmployeeAdvanceStatus.Approved;
                    else if (t.Outstanding == 0m)
                        effectiveStatus = EmployeeAdvanceStatus.Settled;
                    else
                        effectiveStatus = EmployeeAdvanceStatus.Disbursed;
                }

                if (!request.IncludeSettled && effectiveStatus == EmployeeAdvanceStatus.Settled)
                    continue;

                if (effectiveStatus == EmployeeAdvanceStatus.Approved)
                {
                    awaitingCount++;
                    grandApprovedAwaiting += a.PrincipalAmount;
                }
                else if (effectiveStatus == EmployeeAdvanceStatus.Disbursed)
                {
                    activeCount++;
                    grandActiveCount++;
                }
                else if (effectiveStatus == EmployeeAdvanceStatus.Settled)
                {
                    settledCount++;
                }

                empDisbursed += t.NetDisbursed;
                empCashRepaid += t.NetCashRepaid;
                empSalaryDeducted += t.NetSalaryDeducted;
                empOutstanding += t.Outstanding;

                loanSummaries.Add(new EmployeeAdvanceLoanSummaryDto(
                    a.Id,
                    a.AdvanceType,
                    effectiveStatus,
                    a.BranchId,
                    a.BranchId.HasValue ? branchNames.GetValueOrDefault(a.BranchId.Value, string.Empty) : null,
                    a.AdvanceDate,
                    t.NetDisbursed > 0m ? a.DisbursementDate : null,
                    a.PrincipalAmount,
                    t.NetDisbursed,
                    t.NetCashRepaid,
                    t.NetSalaryDeducted,
                    t.Outstanding));
            }

            if (loanSummaries.Count == 0)
                continue;

            grandDisbursed += empDisbursed;
            grandCashRepaid += empCashRepaid;
            grandSalaryDeducted += empSalaryDeducted;
            grandOutstanding += empOutstanding;

            employeeRows.Add(new EmployeeAdvanceBalanceRowDto(
                EmployeeUserId: group.Key,
                EmployeeName: userNames.GetValueOrDefault(group.Key, string.Empty),
                ActiveAdvanceCount: activeCount,
                SettledAdvanceCount: settledCount,
                ApprovedAwaitingDisbursementCount: awaitingCount,
                TotalDisbursed: Money.Round2(empDisbursed),
                TotalCashRepaid: Money.Round2(empCashRepaid),
                TotalSalaryDeducted: Money.Round2(empSalaryDeducted),
                TotalOutstanding: Money.Round2(empOutstanding),
                Advances: loanSummaries));
        }

        employeeRows = employeeRows
            .OrderByDescending(r => r.TotalOutstanding)
            .ThenBy(r => r.EmployeeName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new EmployeeAdvanceBalancesReportDto(
            AccountingClassification: "EmployeeReceivable",
            IncludedInExpenses: false,
            AsOfDate: request.AsOfDate,
            BranchId: request.BranchId,
            EmployeeUserId: request.EmployeeUserId,
            TotalApprovedAwaitingDisbursement: Money.Round2(grandApprovedAwaiting),
            TotalDisbursed: Money.Round2(grandDisbursed),
            TotalCashRepaid: Money.Round2(grandCashRepaid),
            TotalSalaryDeducted: Money.Round2(grandSalaryDeducted),
            TotalOutstanding: Money.Round2(grandOutstanding),
            ActiveLoanCount: grandActiveCount,
            EmployeeCount: employeeRows.Count,
            Employees: employeeRows);
    }
}
