using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Common;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Identity.Roles.CreateRole;

public class CreateRoleHandler : IRequestHandler<CreateRoleCommand, Guid>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IPermissionChecker _permissionChecker;

    public CreateRoleHandler(IAppDbContext db, IAccessScope scope, IPermissionChecker permissionChecker)
    {
        _db = db;
        _scope = scope;
        _permissionChecker = permissionChecker;
    }

    public async Task<Guid> Handle(CreateRoleCommand request, CancellationToken ct)
    {
        var invalid = request.PermissionCodes.Where(c => !_permissionChecker.IsValidPermissionCode(c)).ToList();
        if (invalid.Count > 0)
            throw new DomainValidationException("invalid_permission_code",
                $"Unknown permission code(s): {string.Join(", ", invalid)}");

        var trimmedName = request.Name.Trim();
        if (string.Equals(trimmedName, StandardRoles.Owner, StringComparison.OrdinalIgnoreCase))
            throw new DomainValidationException("owner_role_immutable",
                "Cannot create an additional 'Owner' role.");

        var exists = await _db.Set<Role>()
            .AnyAsync(r => r.TenantId == _scope.TenantId && r.Name.ToLower() == trimmedName.ToLower(), ct);
        if (exists)
            throw new DomainValidationException("role_name_taken",
                $"A role named '{trimmedName}' already exists.");

        var role = Role.Create(_scope.TenantId, trimmedName, isOwner: false);
        await _db.Set<Role>().AddAsync(role, ct);

        foreach (var code in request.PermissionCodes.Distinct(StringComparer.Ordinal))
            await _db.Set<RolePermission>().AddAsync(RolePermission.Create(role.Id, code), ct);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PersistenceExceptionHelper.IsUniqueViolation(ex, "ux_roles_tenant_lower_name"))
        {
            throw new DomainValidationException("role_name_taken",
                $"A role named '{trimmedName}' already exists.");
        }
        return role.Id;
    }
}
