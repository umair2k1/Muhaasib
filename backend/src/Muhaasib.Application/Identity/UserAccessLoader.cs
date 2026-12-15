using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Identity;

internal sealed record LoadedUserAccess(
    bool AllBranches,
    bool IsOwner,
    IReadOnlyList<Guid> BranchIds,
    IReadOnlyList<string> Permissions);

internal static class UserAccessLoader
{
    public static async Task<LoadedUserAccess> LoadAsync(
        IAppDbContext db,
        Guid userId,
        Guid tenantId,
        CancellationToken ct)
    {
        var assignedRoles = await (
            from a in db.Set<UserRoleAssignment>().IgnoreQueryFilters()
            join r in db.Set<Role>().IgnoreQueryFilters() on a.RoleId equals r.Id
            join b in db.Set<Branch>().IgnoreQueryFilters() on a.BranchId equals b.Id into branchGroup
            from b in branchGroup.DefaultIfEmpty()
            where a.UserId == userId && r.TenantId == tenantId
            select new { r.Id, r.IsOwner, BranchId = (Guid?)b.Id }
        ).Distinct().ToListAsync(ct);

        // Only tenant-wide Owner assignments (branch_id IS NULL) confer Owner authority; legacy branch-scoped assignments do not escalate.
        var isOwner = assignedRoles.Any(r => r.IsOwner && r.BranchId == null);
        // Requirements §4.3: Both Owners and Workers have cross-shop access across all locations.
        var allBranches = assignedRoles.Count > 0;

        IReadOnlyList<string> permissions;
        if (isOwner)
        {
            permissions = PermissionCatalog.All.ToList();
        }
        else
        {
            var roleIds = assignedRoles.Select(r => r.Id).ToList();
            permissions = await db.Set<RolePermission>().IgnoreQueryFilters()
                .Where(rp => roleIds.Contains(rp.RoleId))
                .Select(rp => rp.PermissionCode)
                .Distinct()
                .ToListAsync(ct);
        }

        var userBranchIds = await db.Set<UserBranch>().IgnoreQueryFilters()
            .Where(ub => ub.UserId == userId)
            .OrderByDescending(ub => ub.IsDefault)
            .Select(ub => ub.BranchId)
            .ToListAsync(ct);

        return new LoadedUserAccess(allBranches, isOwner, userBranchIds, permissions);
    }

    public static async Task<bool> IsLiveOwnerAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid userId,
        CancellationToken ct)
    {
        var ownerIds = await GetLiveOwnerUserIdsAsync(db, tenantId, new[] { userId }, ct);
        return ownerIds.Contains(userId);
    }

    public static async Task<HashSet<Guid>> GetLiveOwnerUserIdsAsync(
        IAppDbContext db,
        Guid tenantId,
        IReadOnlyCollection<Guid> userIds,
        CancellationToken ct)
    {
        if (userIds.Count == 0)
            return new HashSet<Guid>();

        var rows = await (
            from a in db.Set<UserRoleAssignment>().IgnoreQueryFilters()
            join r in db.Set<Role>().IgnoreQueryFilters() on a.RoleId equals r.Id
            join b in db.Set<Branch>().IgnoreQueryFilters() on a.BranchId equals b.Id into branchGroup
            from b in branchGroup.DefaultIfEmpty()
            where userIds.Contains(a.UserId) && r.TenantId == tenantId && r.IsOwner
            select new { a.UserId, BranchId = (Guid?)b.Id }
        ).ToListAsync(ct);

        return rows
            .Where(x => x.BranchId == null)
            .Select(x => x.UserId)
            .ToHashSet();
    }
}
