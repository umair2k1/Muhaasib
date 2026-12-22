using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Identity;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.Wasooli;

internal static class WasooliHelper
{
    public static async Task<LoadedUserAccess> LoadLiveAccessAsync(
        IAppDbContext db,
        IAccessScope scope,
        CancellationToken ct)
        => await UserAccessLoader.LoadAsync(db, scope.UserId, scope.TenantId, ct);

    public static bool HasManageAccess(LoadedUserAccess access)
        => access.IsOwner || access.Permissions.Contains(PermissionCatalog.WasooliManage, StringComparer.OrdinalIgnoreCase);

    public static bool HasCollectAccess(LoadedUserAccess access)
        => access.IsOwner
            || access.Permissions.Contains(PermissionCatalog.WasooliCollect, StringComparer.OrdinalIgnoreCase)
            || access.Permissions.Contains(PermissionCatalog.WasooliManage, StringComparer.OrdinalIgnoreCase);

    public static async Task<LoadedUserAccess> EnsureManageAccessAsync(
        IAppDbContext db,
        IAccessScope scope,
        string errorMessage,
        CancellationToken ct)
    {
        var access = await LoadLiveAccessAsync(db, scope, ct);
        if (!HasManageAccess(access))
            throw new DomainException("forbidden", errorMessage);
        return access;
    }

    /// <summary>
    /// Enforces that deposit decisions (Verify/Reject) are authorized for the deposit's own shop:
    /// a tenant-wide Owner, a tenant-wide <c>wasooli:manage</c> grant, or a branch-scoped grant matching <paramref name="branchId"/>.
    /// </summary>
    public static async Task EnsureCanManageBranchAsync(
        IAppDbContext db,
        IAccessScope scope,
        Guid branchId,
        string errorMessage,
        CancellationToken ct)
    {
        var assignedRoles = await (
            from a in db.Set<UserRoleAssignment>().IgnoreQueryFilters()
            join r in db.Set<Role>().IgnoreQueryFilters() on a.RoleId equals r.Id
            join b in db.Set<Branch>().IgnoreQueryFilters() on a.BranchId equals b.Id into branchGroup
            from b in branchGroup.DefaultIfEmpty()
            where a.UserId == scope.UserId && r.TenantId == scope.TenantId
            select new { r.Id, r.IsOwner, BranchId = (Guid?)b.Id }
        ).Distinct().ToListAsync(ct);

        if (assignedRoles.Any(r => r.IsOwner && r.BranchId == null))
            return;

        var eligibleRoleIds = assignedRoles
            .Where(r => r.BranchId == null || r.BranchId == branchId)
            .Select(r => r.Id)
            .Distinct()
            .ToList();

        if (eligibleRoleIds.Count == 0)
            throw new DomainException("forbidden", errorMessage);

        var hasPermission = await db.Set<RolePermission>().IgnoreQueryFilters()
            .AnyAsync(rp => eligibleRoleIds.Contains(rp.RoleId)
                && rp.PermissionCode == PermissionCatalog.WasooliManage, ct);

        if (!hasPermission)
            throw new DomainException("forbidden", errorMessage);
    }

    public static void ValidateDeviceAttribution(IAccessScope scope, IClientRequestContext? clientContext)
    {
        var deviceId = RequestAttribution.ResolveDeviceId(scope, clientContext);
        if (string.IsNullOrWhiteSpace(deviceId))
            throw new DomainValidationException("device_id_required", "A non-empty device identifier is required for wasooli operations.");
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
            throw new DomainValidationException(
                "non_shop_location_not_allowed",
                $"Location '{branch.Name}' does not maintain a cash balance and cannot accept wasooli cash deposits.");

        return branch;
    }

    public static async Task<decimal> GetWorkerCashInHandAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid workerUserId,
        CancellationToken ct)
    {
        var sums = await db.Set<WorkerCashLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.WorkerUserId == workerUserId)
            .GroupBy(e => 1)
            .Select(g => new { Debit = g.Sum(x => x.Debit), Credit = g.Sum(x => x.Credit) })
            .FirstOrDefaultAsync(ct);

        return sums is null ? 0m : sums.Debit - sums.Credit;
    }

    public static async Task<decimal> GetWorkerPendingDepositAmountAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid workerUserId,
        CancellationToken ct)
    {
        return await db.Set<WasooliDeposit>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(d => d.TenantId == tenantId
                && d.WorkerUserId == workerUserId
                && d.Status == WasooliDepositStatus.PendingVerification)
            .SumAsync(d => (decimal?)d.DeclaredDepositAmount, ct) ?? 0m;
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

    public static async Task<Dictionary<Guid, Customer>> LoadCustomersMapAsync(
        IAppDbContext db,
        Guid tenantId,
        IEnumerable<Guid> customerIds,
        CancellationToken ct)
    {
        var ids = customerIds.Where(id => id != Guid.Empty).Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<Guid, Customer>();

        return await db.Set<Customer>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId && ids.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, ct);
    }

    public static async Task<IReadOnlyList<WasooliAssignmentDto>> BuildAssignmentDtosAsync(
        IAppDbContext db,
        Guid tenantId,
        IReadOnlyList<WasooliAssignment> assignments,
        int recentPaymentsLimit,
        CancellationToken ct)
    {
        if (assignments.Count == 0)
            return Array.Empty<WasooliAssignmentDto>();

        var userIds = assignments
            .SelectMany(a => new[] { a.WorkerUserId, a.AssignedByUserId, a.CancelledByUserId ?? Guid.Empty })
            .ToList();
        var customerIds = assignments.Select(a => a.CustomerId).Distinct().ToList();
        var assignmentIds = assignments.Select(a => a.Id).ToList();
        var branchIds = assignments.Where(a => a.BranchId.HasValue).Select(a => a.BranchId!.Value).ToList();

        var customers = await LoadCustomersMapAsync(db, tenantId, customerIds, ct);
        var userNames = await LoadUserNamesAsync(db, tenantId, userIds, ct);

        var consolidatedBalances = await db.Set<CustomerLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId && customerIds.Contains(e.CustomerId))
            .GroupBy(e => e.CustomerId)
            .Select(g => new { CustomerId = g.Key, Balance = g.Sum(e => e.Debit - e.Credit) })
            .ToDictionaryAsync(x => x.CustomerId, x => Math.Max(0m, x.Balance), ct);

        var branchBalances = await db.Set<CustomerLedgerEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId && customerIds.Contains(e.CustomerId) && e.BranchId != null)
            .GroupBy(e => new { e.CustomerId, BranchId = e.BranchId!.Value })
            .Select(g => new { g.Key.CustomerId, g.Key.BranchId, Balance = g.Sum(e => e.Debit - e.Credit) })
            .ToDictionaryAsync(x => (x.CustomerId, x.BranchId), x => Math.Max(0m, x.Balance), ct);

        var collectedByAssignment = await db.Set<WasooliCollection>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.AssignmentId != null && assignmentIds.Contains(c.AssignmentId.Value))
            .GroupBy(c => c.AssignmentId!.Value)
            .Select(g => new { AssignmentId = g.Key, Total = g.Sum(x => x.Amount) })
            .ToDictionaryAsync(x => x.AssignmentId, x => x.Total, ct);

        var paymentsByCustomer = new Dictionary<Guid, List<CustomerAccountPayment>>();
        var wasooliByPaymentId = new Dictionary<Guid, (Guid Id, string Source)>();
        var paymentBranchIds = new List<Guid>();

        if (recentPaymentsLimit > 0)
        {
            var recentPaymentsRaw = await db
                .GetRecentCustomerAccountPayments(tenantId, customerIds.ToArray(), recentPaymentsLimit)
                .OrderByDescending(p => p.CreatedAt)
                .ThenByDescending(p => p.Id)
                .ToListAsync(ct);

            paymentsByCustomer = recentPaymentsRaw
                .GroupBy(p => p.CustomerId)
                .ToDictionary(g => g.Key, g => g.ToList());

            var recentPaymentIds = recentPaymentsRaw.Select(p => p.Id).Distinct().ToList();
            if (recentPaymentIds.Count > 0)
            {
                wasooliByPaymentId = (await db.Set<WasooliCollection>()
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(c => c.TenantId == tenantId && recentPaymentIds.Contains(c.CustomerAccountPaymentId))
                    .Select(c => new { c.CustomerAccountPaymentId, c.Id, c.Source })
                    .ToListAsync(ct))
                    .ToDictionary(x => x.CustomerAccountPaymentId, x => (x.Id, x.Source));
                paymentBranchIds = recentPaymentsRaw.Select(p => p.BranchId).Distinct().ToList();
            }
        }

        var allBranchIds = branchIds
            .Concat(paymentBranchIds)
            .Distinct()
            .ToList();
        var branchNames = await LoadBranchNamesAsync(db, tenantId, allBranchIds, ct);

        var result = new List<WasooliAssignmentDto>(assignments.Count);
        foreach (var a in assignments)
        {
            customers.TryGetValue(a.CustomerId, out var customer);
            var consolidated = consolidatedBalances.GetValueOrDefault(a.CustomerId, 0m);
            decimal? branchOutstanding = a.BranchId.HasValue
                ? branchBalances.GetValueOrDefault((a.CustomerId, a.BranchId.Value), 0m)
                : null;
            var collected = collectedByAssignment.GetValueOrDefault(a.Id, 0m);
            decimal? remaining = a.TargetAmount.HasValue
                ? Math.Max(0m, a.TargetAmount.Value - collected)
                : null;

            var recent = paymentsByCustomer.TryGetValue(a.CustomerId, out var pList)
                ? pList.Select(p =>
                {
                    var hasWasooli = wasooliByPaymentId.TryGetValue(p.Id, out var wc);
                    return new WasooliPaymentHistoryItemDto(
                        p.Id,
                        p.BranchId,
                        branchNames.GetValueOrDefault(p.BranchId, string.Empty),
                        p.Amount,
                        p.PaymentMode,
                        p.PaymentDate,
                        p.Reference,
                        hasWasooli ? wc.Id : null,
                        hasWasooli ? wc.Source : null,
                        p.CreatedAt);
                }).ToList()
                : new List<WasooliPaymentHistoryItemDto>();

            result.Add(new WasooliAssignmentDto(
                a.Id,
                a.WorkerUserId,
                userNames.GetValueOrDefault(a.WorkerUserId, string.Empty),
                a.CustomerId,
                customer?.Name ?? string.Empty,
                customer?.Phone,
                customer?.Address,
                a.BranchId,
                a.BranchId.HasValue ? branchNames.GetValueOrDefault(a.BranchId.Value, string.Empty) : null,
                consolidated,
                branchOutstanding,
                a.TargetAmount,
                collected,
                remaining,
                a.DueDate,
                a.Notes,
                a.Status,
                a.AssignedByUserId,
                userNames.GetValueOrDefault(a.AssignedByUserId, string.Empty),
                a.CreatedAt,
                a.UpdatedAt,
                a.CompletedAt,
                a.CancelledAt,
                a.CancelledByUserId,
                a.CancelReason,
                a.RowVersion,
                recent));
        }

        return result;
    }

    public static WasooliDepositDto MapDepositDto(
        WasooliDeposit d,
        IReadOnlyDictionary<Guid, string> userNames,
        IReadOnlyDictionary<Guid, string> branchNames,
        decimal cashInHandAfter)
        => new(
            d.Id,
            d.WorkerUserId,
            userNames.GetValueOrDefault(d.WorkerUserId, string.Empty),
            d.BranchId,
            branchNames.GetValueOrDefault(d.BranchId, string.Empty),
            d.DeclaredDepositAmount,
            d.VerifiedAmount,
            d.DiscrepancyAmount,
            d.Source,
            d.Status,
            d.DepositDate,
            d.SubmittedByUserId,
            userNames.GetValueOrDefault(d.SubmittedByUserId, string.Empty),
            d.SubmittedAt,
            d.VerifiedByUserId,
            d.VerifiedByUserId.HasValue ? userNames.GetValueOrDefault(d.VerifiedByUserId.Value, string.Empty) : null,
            d.VerifiedAt,
            d.Notes,
            d.VerificationNotes,
            d.DeviceId,
            d.OperationId,
            d.RowVersion,
            cashInHandAfter);
}
