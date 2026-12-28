using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Behaviors;

public class LiveDbPermissionBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private readonly IAccessScope _scope;
    private readonly IAppDbContext _db;
    private readonly IBranchContext? _branchContext;

    public LiveDbPermissionBehavior(IAccessScope scope, IAppDbContext db, IBranchContext? branchContext = null)
    {
        _scope = scope;
        _db = db;
        _branchContext = branchContext;
    }

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        var requiresOwner = request is IRequiresOwner;
        var highImpact = request as IHighImpactOperation;
        if (!requiresOwner && highImpact is null)
            return await next();

        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        // INonTransactionalRequest skips TransactionBehavior, so open a short read-only transaction
        // when querying RLS-protected tables without an ambient transaction.
        await using var ownTx = _scope.HasTenantContext && _db.Database.CurrentTransaction is null
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;
        if (ownTx is not null)
        {
            await _db.ExecuteRawSqlAsync("SET LOCAL transaction_read_only = on", Array.Empty<object>(), cancellationToken);
        }

        // NO CACHE. Direct DB query, every time, inside the ambient (or short read-only) transaction.
        var assignedRoles = await (
            from a in _db.Set<UserRoleAssignment>().IgnoreQueryFilters()
            join r in _db.Set<Role>().IgnoreQueryFilters() on a.RoleId equals r.Id
            join b in _db.Set<Branch>().IgnoreQueryFilters() on a.BranchId equals b.Id into branchGroup
            from b in branchGroup.DefaultIfEmpty()
            where a.UserId == _scope.UserId && r.TenantId == _scope.TenantId
            select new { r.Id, r.IsOwner, BranchId = (Guid?)b.Id }
        ).Distinct().ToListAsync(cancellationToken);

        var isLiveOwner = assignedRoles.Any(r => r.IsOwner && r.BranchId == null);
        if (requiresOwner && !isLiveOwner)
        {
            throw new DomainException("forbidden", "Missing required Owner role (live check).");
        }

        if (highImpact is not null && !isLiveOwner)
        {
            var targetBranchId = _branchContext?.CurrentBranchId;
            var eligibleRoles = targetBranchId.HasValue
                ? assignedRoles.Where(r => r.BranchId == null || r.BranchId == targetBranchId.Value)
                : assignedRoles;
            var roleIds = eligibleRoles.Select(r => r.Id).Distinct().ToList();
            var hasLivePermission = await _db.Set<RolePermission>().IgnoreQueryFilters()
                .Where(rp => roleIds.Contains(rp.RoleId) && rp.PermissionCode == highImpact.RequiredPermission)
                .AnyAsync(cancellationToken);

            if (!hasLivePermission)
            {
                throw new DomainException("forbidden",
                    $"Missing required permission (live check): {highImpact.RequiredPermission}");
            }
        }

        // Also re-check the user is still active (covers deactivation mid-session even
        // faster than the token_version cache would).
        var stillActive = await _db.Set<User>().IgnoreQueryFilters()
            .Where(u => u.Id == _scope.UserId)
            .Select(u => u.IsActive)
            .FirstOrDefaultAsync(cancellationToken);

        if (!stillActive)
            throw new DomainException("forbidden", "Account is no longer active.");

        if (ownTx is not null)
        {
            await ownTx.CommitAsync(cancellationToken);
            await ownTx.DisposeAsync();
        }

        return await next();
    }
}
