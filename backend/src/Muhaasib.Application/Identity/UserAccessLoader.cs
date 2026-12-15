using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Identity;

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
            where a.UserId == userId && r.TenantId == tenantId
            select new { r.Id, r.IsOwner }
        ).Distinct().ToListAsync(ct);

        var isOwner = assignedRoles.Any(r => r.IsOwner);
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
}
