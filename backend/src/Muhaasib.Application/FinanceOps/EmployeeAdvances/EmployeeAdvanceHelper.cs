using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.FinanceOps;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.FinanceOps.EmployeeAdvances;

internal sealed record AdvanceLedgerTotals(
    decimal NetDisbursed,
    decimal NetCashRepaid,
    decimal NetSalaryDeducted,
    decimal Outstanding);

internal static class EmployeeAdvanceHelper
{
    public static string RequireDeviceId(IAccessScope scope, IClientRequestContext? clientContext)
    {
        var deviceId = RequestAttribution.ResolveDeviceId(scope, clientContext);
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            throw new DomainValidationException(
                "device_id_required",
                "A non-empty X-Device-Id header is required for employee advance operations.");
        }

        return deviceId.Trim();
    }

    public static async Task<User> LoadTenantUserOrThrowAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid userId,
        string errorCode,
        string label,
        CancellationToken ct)
    {
        if (userId == Guid.Empty)
            throw new DomainValidationException(errorCode, $"{label} ID is required.");

        return await db.Set<User>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.TenantId == tenantId && u.Id == userId, ct)
            ?? throw new DomainValidationException(errorCode, $"{label} '{userId}' was not found.");
    }

    public static async Task<Branch> LoadTenantBranchOrThrowAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid branchId,
        bool requireActive,
        bool requireCashBalance,
        CancellationToken ct)
    {
        if (branchId == Guid.Empty)
            throw new DomainValidationException("branch_context_required", "Branch ID is required.");

        var branch = await db.Set<Branch>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Id == branchId, ct)
            ?? throw new DomainValidationException("branch_not_found", $"Branch '{branchId}' was not found.");

        if (requireActive && !branch.IsActive)
            throw new DomainValidationException("branch_inactive", $"Branch '{branch.Name}' is inactive.");

        if (requireCashBalance && !branch.MaintainsCashBalance)
        {
            throw new DomainValidationException(
                "non_shop_location_not_allowed",
                $"Location '{branch.Name}' does not maintain a cash balance for employee advance cash movements.");
        }

        return branch;
    }

    public static async Task<AdvanceLedgerTotals> ComputeTotalsAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid advanceId,
        CancellationToken ct)
    {
        var entries = await db.Set<EmployeeAdvanceLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.AdvanceId == advanceId)
            .Select(e => new { e.Id, e.EntryType, e.Debit, e.Credit, e.ReversedEntryId })
            .ToListAsync(ct);

        return ComputeTotalsFromEntries(entries.Select(e => (e.Id, e.EntryType, e.Debit, e.Credit, e.ReversedEntryId)));
    }

    public static AdvanceLedgerTotals ComputeTotalsFromEntries(
        IEnumerable<(Guid Id, string EntryType, decimal Debit, decimal Credit, Guid? ReversedEntryId)> entries)
    {
        var list = entries as IReadOnlyCollection<(Guid Id, string EntryType, decimal Debit, decimal Credit, Guid? ReversedEntryId)>
            ?? entries.ToList();

        var entryTypeById = list.ToDictionary(e => e.Id, e => e.EntryType);
        decimal netDisbursed = 0m;
        decimal netCashRepaid = 0m;
        decimal netSalaryDeducted = 0m;
        decimal outstanding = 0m;

        foreach (var e in list)
        {
            outstanding += e.Debit - e.Credit;

            switch (e.EntryType)
            {
                case EmployeeAdvanceLedgerEntryType.Disbursement:
                    netDisbursed += e.Debit;
                    break;
                case EmployeeAdvanceLedgerEntryType.DisbursementReversal:
                    netDisbursed -= e.Credit;
                    break;
                case EmployeeAdvanceLedgerEntryType.Repayment:
                    netCashRepaid += e.Credit;
                    break;
                case EmployeeAdvanceLedgerEntryType.SalaryDeduction:
                    netSalaryDeducted += e.Credit;
                    break;
                case EmployeeAdvanceLedgerEntryType.RepaymentReversal:
                    if (e.ReversedEntryId.HasValue
                        && entryTypeById.TryGetValue(e.ReversedEntryId.Value, out var origType)
                        && origType == EmployeeAdvanceLedgerEntryType.SalaryDeduction)
                    {
                        netSalaryDeducted -= e.Debit;
                    }
                    else
                    {
                        netCashRepaid -= e.Debit;
                    }
                    break;
            }
        }

        return new AdvanceLedgerTotals(
            Money.Round2(Math.Max(0m, netDisbursed)),
            Money.Round2(Math.Max(0m, netCashRepaid)),
            Money.Round2(Math.Max(0m, netSalaryDeducted)),
            Money.Round2(outstanding));
    }

    public static async Task<Dictionary<Guid, string>> LoadUserNamesAsync(
        IAppDbContext db,
        Guid tenantId,
        IEnumerable<Guid> userIds,
        CancellationToken ct)
    {
        var ids = userIds.Where(id => id != Guid.Empty).Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<Guid, string>();

        return await db.Set<User>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.TenantId == tenantId && ids.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
    }

    public static async Task<Dictionary<Guid, string>> LoadBranchNamesAsync(
        IAppDbContext db,
        Guid tenantId,
        IEnumerable<Guid> branchIds,
        CancellationToken ct)
    {
        var ids = branchIds.Where(id => id != Guid.Empty).Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<Guid, string>();

        return await db.Set<Branch>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId && ids.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, b => b.Name, ct);
    }

    public static async Task<IReadOnlyList<EmployeeAdvanceDto>> MapAdvanceDtosAsync(
        IAppDbContext db,
        Guid tenantId,
        IReadOnlyList<EmployeeAdvance> advances,
        CancellationToken ct)
    {
        if (advances.Count == 0)
            return Array.Empty<EmployeeAdvanceDto>();

        var advanceIds = advances.Select(a => a.Id).ToList();
        var userIds = advances.SelectMany(a => new[]
        {
            a.EmployeeUserId,
            a.CreatedByUserId,
            a.ApprovedByUserId,
            a.DisbursedByUserId ?? Guid.Empty,
            a.CancelledByUserId ?? Guid.Empty
        });
        var branchIds = advances.Where(a => a.BranchId.HasValue).Select(a => a.BranchId!.Value);

        var userNames = await LoadUserNamesAsync(db, tenantId, userIds, ct);
        var branchNames = await LoadBranchNamesAsync(db, tenantId, branchIds, ct);

        var entries = await db.Set<EmployeeAdvanceLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId && advanceIds.Contains(e.AdvanceId))
            .Select(e => new { e.Id, e.AdvanceId, e.EntryType, e.Debit, e.Credit, e.ReversedEntryId })
            .ToListAsync(ct);

        var totalsByAdvance = entries
            .GroupBy(e => e.AdvanceId)
            .ToDictionary(
                g => g.Key,
                g => ComputeTotalsFromEntries(g.Select(e => (e.Id, e.EntryType, e.Debit, e.Credit, e.ReversedEntryId))));

        return advances.Select(a => MapAdvanceDto(
            a,
            totalsByAdvance.GetValueOrDefault(a.Id, new AdvanceLedgerTotals(0m, 0m, 0m, 0m)),
            userNames,
            branchNames)).ToList();
    }

    public static EmployeeAdvanceDto MapAdvanceDto(
        EmployeeAdvance a,
        AdvanceLedgerTotals totals,
        IReadOnlyDictionary<Guid, string> userNames,
        IReadOnlyDictionary<Guid, string> branchNames)
        => new(
            a.Id,
            a.EmployeeUserId,
            userNames.GetValueOrDefault(a.EmployeeUserId, string.Empty),
            a.BranchId,
            a.BranchId.HasValue ? branchNames.GetValueOrDefault(a.BranchId.Value, string.Empty) : null,
            a.AdvanceType,
            a.PrincipalAmount,
            totals.NetDisbursed,
            totals.NetCashRepaid,
            totals.NetSalaryDeducted,
            totals.Outstanding,
            a.AdvanceDate,
            a.Status,
            a.Notes,
            a.CreatedByUserId,
            userNames.GetValueOrDefault(a.CreatedByUserId, string.Empty),
            a.CreatedByDeviceId,
            a.CreatedAt,
            a.ApprovedByUserId,
            userNames.GetValueOrDefault(a.ApprovedByUserId, string.Empty),
            a.ApprovedByDeviceId,
            a.ApprovedAt,
            a.DisbursedByUserId,
            a.DisbursedByUserId.HasValue ? userNames.GetValueOrDefault(a.DisbursedByUserId.Value, string.Empty) : null,
            a.DisbursedByDeviceId,
            a.DisbursedAt,
            a.DisbursementDate,
            a.DisbursementPaymentMode,
            a.DisbursementPaymentAccountId,
            a.DisbursementReference,
            a.SettledAt,
            a.CancelledByUserId,
            a.CancelledByUserId.HasValue ? userNames.GetValueOrDefault(a.CancelledByUserId.Value, string.Empty) : null,
            a.CancelledAt,
            a.CancelReason,
            a.UpdatedAt,
            a.RowVersion);

    public static bool IsUniqueViolationFor(DbUpdateException ex, string indexName)
    {
        var current = ex.InnerException;
        while (current is not null)
        {
            if (current is DbException dbEx
                && string.Equals(dbEx.SqlState, "23505", StringComparison.Ordinal)
                && current.Message.Contains(indexName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            current = current.InnerException;
        }
        return false;
    }
}
