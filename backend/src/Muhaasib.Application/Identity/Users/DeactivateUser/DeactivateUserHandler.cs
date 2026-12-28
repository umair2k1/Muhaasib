using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Identity.Users.DeactivateUser;

public class DeactivateUserHandler : IRequestHandler<DeactivateUserCommand>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IMemoryCache? _cache;
    private readonly TokenVersionCacheCoordinator? _tokenVersionCoordinator;
    private readonly TransactionPostCommitContext? _postCommit;
    private readonly IAuditWriter? _audit;

    public DeactivateUserHandler(
        IAppDbContext db,
        IAccessScope scope,
        IMemoryCache? cache = null,
        TokenVersionCacheCoordinator? tokenVersionCoordinator = null,
        TransactionPostCommitContext? postCommit = null,
        IAuditWriter? audit = null)
    {
        _db = db;
        _scope = scope;
        _cache = cache;
        _tokenVersionCoordinator = tokenVersionCoordinator;
        _postCommit = postCommit;
        _audit = audit;
    }

    public async Task Handle(DeactivateUserCommand request, CancellationToken ct)
    {
        var user = await _db.Set<User>()
            .FirstOrDefaultAsync(u => u.Id == request.UserId && u.TenantId == _scope.TenantId, ct);
        if (user is null)
            throw new DomainException("user_not_found", "The specified user does not exist in this tenant.");

        user.Deactivate();

        var activeTokens = await _db.Set<RefreshToken>().IgnoreQueryFilters()
            .Where(t => t.UserId == user.Id && !t.IsRevoked)
            .ToListAsync(ct);
        foreach (var token in activeTokens)
        {
            token.Revoke();
        }

        if (_audit is not null)
        {
            await _audit.WriteAsync(
                branchId: null,
                action: "user.deactivated",
                entityType: "User",
                entityId: user.Id.ToString(),
                changes: new { user.Email, RevokedRefreshTokens = activeTokens.Count },
                ct: ct);
        }

        if (_cache is not null)
        {
            TokenVersionCacheCoordinator.InvalidateAfterCommit(_postCommit, _tokenVersionCoordinator, _cache, user.Id);
        }
        await _db.SaveChangesAsync(ct);
    }
}
