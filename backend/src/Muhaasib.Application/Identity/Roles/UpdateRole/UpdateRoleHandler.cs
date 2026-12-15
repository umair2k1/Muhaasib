using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Common;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Identity.Roles.UpdateRole;

public class UpdateRoleHandler : IRequestHandler<UpdateRoleCommand>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IPermissionChecker _permissionChecker;
    private readonly IMemoryCache _cache;
    private readonly IAuditWriter _audit;
    private readonly TokenVersionCacheCoordinator? _tokenVersionCoordinator;
    private readonly TransactionPostCommitContext? _postCommit;

    public UpdateRoleHandler(
        IAppDbContext db,
        IAccessScope scope,
        IPermissionChecker permissionChecker,
        IMemoryCache cache,
        IAuditWriter audit,
        TokenVersionCacheCoordinator? tokenVersionCoordinator = null,
        TransactionPostCommitContext? postCommit = null)
    {
        _db = db;
        _scope = scope;
        _permissionChecker = permissionChecker;
        _cache = cache;
        _audit = audit;
        _tokenVersionCoordinator = tokenVersionCoordinator;
        _postCommit = postCommit;
    }

    public async Task Handle(UpdateRoleCommand request, CancellationToken ct)
    {
        var invalid = request.PermissionCodes.Where(c => !_permissionChecker.IsValidPermissionCode(c)).ToList();
        if (invalid.Count > 0)
            throw new DomainValidationException("invalid_permission_code",
                $"Unknown permission code(s): {string.Join(", ", invalid)}");

        var role = await _db.Set<Role>()
            .FirstOrDefaultAsync(r => r.Id == request.RoleId && r.TenantId == _scope.TenantId, ct);
        if (role is null)
            throw new DomainException("role_not_found", "The specified role does not exist in this tenant.");

        if (role.IsOwner)
            throw new DomainValidationException("owner_role_immutable",
                "The Owner role has fixed full permissions and cannot be modified.");

        var trimmedName = request.Name.Trim();
        if (string.Equals(trimmedName, StandardRoles.Owner, StringComparison.OrdinalIgnoreCase))
            throw new DomainValidationException("owner_role_immutable",
                "Cannot rename a role to 'Owner'.");

        var duplicate = await _db.Set<Role>()
            .AnyAsync(r => r.TenantId == _scope.TenantId
                        && r.Id != role.Id
                        && r.Name.ToLower() == trimmedName.ToLower(), ct);
        if (duplicate)
            throw new DomainValidationException("role_name_taken",
                $"A role named '{trimmedName}' already exists.");

        var oldName = role.Name;
        var existingPerms = await _db.Set<RolePermission>()
            .Where(rp => rp.RoleId == role.Id)
            .ToListAsync(ct);
        var oldCodes = existingPerms.Select(p => p.PermissionCode).OrderBy(c => c, StringComparer.Ordinal).ToList();
        var newCodes = request.PermissionCodes.Distinct(StringComparer.Ordinal).OrderBy(c => c, StringComparer.Ordinal).ToList();

        role.Rename(trimmedName);

        var toRemove = existingPerms.Where(rp => !newCodes.Contains(rp.PermissionCode, StringComparer.Ordinal)).ToList();
        var existingSet = existingPerms.Select(p => p.PermissionCode).ToHashSet(StringComparer.Ordinal);
        var toAdd = newCodes.Where(c => !existingSet.Contains(c)).ToList();

        if (toRemove.Count > 0)
            _db.Set<RolePermission>().RemoveRange(toRemove);
        foreach (var code in toAdd)
            await _db.Set<RolePermission>().AddAsync(RolePermission.Create(role.Id, code), ct);

        // Bump token version for affected users so cached JWT permission claims are refreshed promptly.
        var affectedUserIds = await _db.Set<UserRoleAssignment>()
            .Where(a => a.RoleId == role.Id)
            .Select(a => a.UserId)
            .Distinct()
            .ToListAsync(ct);

        if (affectedUserIds.Count > 0 && (toRemove.Count > 0 || toAdd.Count > 0))
        {
            var affectedUsers = await _db.Set<User>()
                .Where(u => u.TenantId == _scope.TenantId && affectedUserIds.Contains(u.Id))
                .ToListAsync(ct);
            foreach (var user in affectedUsers)
            {
                user.BumpTokenVersion();
                TokenVersionCacheCoordinator.InvalidateAfterCommit(_postCommit, _tokenVersionCoordinator, _cache, user.Id);
            }
        }

        await _audit.WriteAsync(
            branchId: null,
            action: "role_permissions_updated",
            entityType: "Role",
            entityId: role.Id.ToString(),
            changes: new
            {
                oldName,
                newName = role.Name,
                previousPermissions = oldCodes,
                updatedPermissions = newCodes
            },
            ct: ct);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PersistenceExceptionHelper.IsUniqueViolation(ex, "ux_roles_tenant_lower_name"))
        {
            throw new DomainValidationException("role_name_taken",
                $"A role named '{trimmedName}' already exists.");
        }
    }
}
