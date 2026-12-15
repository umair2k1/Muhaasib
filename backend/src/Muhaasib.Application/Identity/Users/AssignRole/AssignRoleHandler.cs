using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Identity.Users.AssignRole;

public class AssignRoleHandler : IRequestHandler<AssignRoleCommand>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;

    public AssignRoleHandler(IAppDbContext db, IAccessScope scope)
    {
        _db = db;
        _scope = scope;
    }

    public async Task Handle(AssignRoleCommand request, CancellationToken ct)
    {
        var user = await _db.Set<User>()
            .FirstOrDefaultAsync(u => u.Id == request.UserId && u.TenantId == _scope.TenantId, ct);
        if (user is null)
            throw new DomainException("user_not_found", "The specified user does not exist in this tenant.");

        var role = await _db.Set<Role>()
            .FirstOrDefaultAsync(r => r.Id == request.RoleId && r.TenantId == _scope.TenantId, ct);
        if (role is null)
            throw new DomainException("role_not_found", "The specified role does not exist in this tenant.");
        if (role.IsOwner && !await UserAccessLoader.IsLiveOwnerAsync(_db, _scope.TenantId, _scope.UserId, ct))
            throw new DomainException("forbidden", "Only an Owner can assign the Owner role.");
        if (role.IsOwner && request.BranchId.HasValue)
            throw new DomainValidationException("owner_role_tenant_wide_only",
                "An Owner role assignment must be tenant-wide (branchId must be null).");

        if (request.BranchId.HasValue)
        {
            var branch = await _db.Set<Branch>()
                .FirstOrDefaultAsync(b => b.Id == request.BranchId.Value && b.TenantId == _scope.TenantId, ct);
            if (branch is null)
                throw new DomainException("branch_not_found", "The specified branch does not exist in this tenant.");

            var exists = await _db.Set<UserRoleAssignment>()
                .AnyAsync(a => a.UserId == request.UserId && a.RoleId == request.RoleId && a.BranchId == request.BranchId.Value, ct);
            if (!exists)
            {
                var assignment = UserRoleAssignment.Create(request.UserId, request.RoleId, request.BranchId.Value);
                await _db.Set<UserRoleAssignment>().AddAsync(assignment, ct);
                await _db.SaveChangesAsync(ct);
            }
        }
        else
        {
            var existingBranchIds = await (
                from a in _db.Set<UserRoleAssignment>()
                join b in _db.Set<Branch>() on a.BranchId equals b.Id into branchGroup
                from b in branchGroup.DefaultIfEmpty()
                where a.UserId == request.UserId && a.RoleId == request.RoleId
                select (Guid?)b.Id
            ).ToListAsync(ct);

            if (!existingBranchIds.Any(bId => bId == null))
            {
                await _db.ExecuteRawSqlAsync(
                    "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES ({0}, {1}, NULL)",
                    new object[] { request.UserId, request.RoleId }, ct);
            }
        }
    }
}
