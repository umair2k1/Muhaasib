using MediatR;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Identity.Password.AdminResetPassword;

public class AdminResetPasswordHandler : IRequestHandler<AdminResetPasswordCommand>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IPasswordHasher _hasher;
    private readonly IAuditWriter _audit;
    private readonly IMemoryCache _cache;
    private readonly TokenVersionCacheCoordinator? _tokenVersionCoordinator;
    private readonly TransactionPostCommitContext? _postCommit;

    public AdminResetPasswordHandler(
        IAppDbContext db,
        IAccessScope scope,
        IPasswordHasher hasher,
        IAuditWriter audit,
        IMemoryCache cache,
        TokenVersionCacheCoordinator? tokenVersionCoordinator = null,
        TransactionPostCommitContext? postCommit = null)
    {
        _db = db;
        _scope = scope;
        _hasher = hasher;
        _audit = audit;
        _cache = cache;
        _tokenVersionCoordinator = tokenVersionCoordinator;
        _postCommit = postCommit;
    }

    public async Task Handle(AdminResetPasswordCommand request, CancellationToken ct)
    {
        var targetUser = await _db.Set<User>().IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.Id == request.UserId && u.TenantId == _scope.TenantId, ct);
        if (targetUser is null)
            throw new DomainException("user_not_found", "The specified user does not exist in this tenant.");

        // Rule: Owner accounts may only be reset by another Owner (verified via Role.IsOwner with tenant-wide assignment)
        var ownerAssignments = await (
            from a in _db.Set<UserRoleAssignment>().IgnoreQueryFilters()
            join r in _db.Set<Role>().IgnoreQueryFilters() on a.RoleId equals r.Id
            join b in _db.Set<Branch>().IgnoreQueryFilters() on a.BranchId equals b.Id into branchGroup
            from b in branchGroup.DefaultIfEmpty()
            where (a.UserId == targetUser.Id || a.UserId == _scope.UserId) && r.TenantId == _scope.TenantId && r.IsOwner
            select new { a.UserId, BranchId = (Guid?)b.Id }
        ).ToListAsync(ct);

        var targetIsOwner = ownerAssignments.Any(x => x.UserId == targetUser.Id && x.BranchId == null);
        var callerIsOwner = ownerAssignments.Any(x => x.UserId == _scope.UserId && x.BranchId == null);

        if (targetIsOwner && !callerIsOwner)
            throw new DomainException("forbidden", "Only an Owner can reset an Owner account password.");

        targetUser.ChangePasswordHash(_hasher.Hash(request.NewTemporaryPassword));
        targetUser.BumpTokenVersion();
        TokenVersionCacheCoordinator.InvalidateAfterCommit(_postCommit, _tokenVersionCoordinator, _cache, targetUser.Id);

        // Revoke all refresh tokens for target user
        var tokens = await _db.Set<RefreshToken>().IgnoreQueryFilters()
            .Where(t => t.UserId == targetUser.Id && !t.IsRevoked)
            .ToListAsync(ct);
        foreach (var t in tokens)
        {
            t.Revoke();
        }

        // Write audit log (never log password material)
        await _audit.WriteAsync(
            branchId: null,
            action: "user.password.reset",
            entityType: "user",
            entityId: targetUser.Id.ToString(),
            changes: new { note = "Admin reset user password" },
            ct: ct);

        await _db.SaveChangesAsync(ct);
    }
}
