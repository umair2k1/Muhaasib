using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.Realtime.AuthorizeRealtimeSubscription;

/// <summary>
/// Authorizes an SSE subscription via TokenVersionBehavior (live token version, device approval,
/// and X-Device-Id match) and loads live-DB branch access rather than trusting JWT claims.
/// </summary>
public sealed record AuthorizeRealtimeSubscriptionQuery(Guid? FilterBranchId = null)
    : IRequest<RealtimeSubscriptionContext>, IReadOnlyRequest;

public sealed class AuthorizeRealtimeSubscriptionHandler
    : IRequestHandler<AuthorizeRealtimeSubscriptionQuery, RealtimeSubscriptionContext>
{
    private readonly IAccessScope _scope;
    private readonly IAppDbContext _db;
    private readonly IClientRequestContext _clientContext;

    public AuthorizeRealtimeSubscriptionHandler(
        IAccessScope scope,
        IAppDbContext db,
        IClientRequestContext clientContext)
    {
        _scope = scope;
        _db = db;
        _clientContext = clientContext;
    }

    public async Task<RealtimeSubscriptionContext> Handle(
        AuthorizeRealtimeSubscriptionQuery request,
        CancellationToken ct)
    {
        if (!_scope.IsAuthenticated || _scope.TenantId == Guid.Empty || _scope.UserId == Guid.Empty)
        {
            throw new DomainException("unauthenticated", "Authentication is required.");
        }

        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            throw new DomainException("device_not_approved", "Your session is not bound to an approved device. Please log in again.");
        }

        var isActive = await _db.Set<User>().IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.Id == _scope.UserId && u.TenantId == _scope.TenantId)
            .Select(u => u.IsActive)
            .FirstOrDefaultAsync(ct);

        if (!isActive)
        {
            throw new DomainException("forbidden", "Account is no longer active.");
        }

        var assignedRoles = await (
            from a in _db.Set<UserRoleAssignment>().IgnoreQueryFilters().AsNoTracking()
            join r in _db.Set<Role>().IgnoreQueryFilters().AsNoTracking() on a.RoleId equals r.Id
            join b in _db.Set<Branch>().IgnoreQueryFilters().AsNoTracking() on a.BranchId equals b.Id into branchGroup
            from b in branchGroup.DefaultIfEmpty()
            where a.UserId == _scope.UserId && r.TenantId == _scope.TenantId
            select new { r.IsOwner, BranchId = (Guid?)b.Id }
        ).Distinct().ToListAsync(ct);

        var isLiveOwner = assignedRoles.Any(r => r.IsOwner && r.BranchId is null);

        var liveBranchIds = await (
            from ub in _db.Set<UserBranch>().IgnoreQueryFilters().AsNoTracking()
            join b in _db.Set<Branch>().IgnoreQueryFilters().AsNoTracking() on ub.BranchId equals b.Id
            where ub.UserId == _scope.UserId && b.TenantId == _scope.TenantId
            select b.Id
        ).Distinct().ToListAsync(ct);

        var roleBranchIds = assignedRoles
            .Where(r => r.BranchId.HasValue)
            .Select(r => r.BranchId!.Value);

        var allowedBranches = new HashSet<Guid>(liveBranchIds);
        allowedBranches.UnionWith(roleBranchIds);

        var allBranches = isLiveOwner || _scope.AllBranches;

        if (request.FilterBranchId.HasValue)
        {
            var requestedBranchId = request.FilterBranchId.Value;
            var branchExists = await _db.Set<Branch>().IgnoreQueryFilters().AsNoTracking()
                .AnyAsync(b => b.Id == requestedBranchId && b.TenantId == _scope.TenantId, ct);
            if (!branchExists || (!allBranches && !allowedBranches.Contains(requestedBranchId)))
            {
                throw new DomainException("forbidden", "You do not have access to the specified branch.");
            }
        }

        return new RealtimeSubscriptionContext(
            TenantId: _scope.TenantId,
            UserId: _scope.UserId,
            DeviceId: deviceId,
            AllBranches: allBranches,
            AllowedBranchIds: allowedBranches,
            FilterBranchId: request.FilterBranchId,
            TokenExpiresAt: null);
    }
}
