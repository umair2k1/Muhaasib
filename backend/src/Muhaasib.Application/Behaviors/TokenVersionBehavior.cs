using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Behaviors;

public class TokenVersionBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private readonly IAccessScope _scope;
    private readonly IAppDbContext _db;
    private readonly IMemoryCache _cache;
    private readonly TokenVersionCacheCoordinator? _coordinator;
    private readonly TransactionPostCommitContext? _postCommit;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);

    public TokenVersionBehavior(
        IAccessScope scope,
        IAppDbContext db,
        IMemoryCache cache,
        TokenVersionCacheCoordinator? coordinator = null,
        TransactionPostCommitContext? postCommit = null)
    {
        _scope = scope;
        _db = db;
        _cache = cache;
        _coordinator = coordinator;
        _postCommit = postCommit;
    }

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        if (!_scope.IsAuthenticated) return await next();

        var cacheKey = TokenVersionCacheCoordinator.CacheKey(_scope.UserId);
        if (!_cache.TryGetValue(cacheKey, out int? currentVersion))
        {
            var expectedEpoch = _postCommit?.TokenVersionSnapshotEpoch ?? _coordinator?.GetEpoch(_scope.UserId) ?? 0L;
            currentVersion = await _db.Set<Muhaasib.Domain.Identity.User>().IgnoreQueryFilters()
                .Where(u => u.Id == _scope.UserId)
                .Select(u => (int?)u.TokenVersion)
                .FirstOrDefaultAsync(cancellationToken);

            if (_coordinator is not null)
            {
                _coordinator.TrySetCached(_scope.UserId, currentVersion, expectedEpoch, _cache, CacheTtl);
            }
            else
            {
                _cache.Set(cacheKey, currentVersion, CacheTtl);
            }
        }

        if (currentVersion is null || currentVersion.Value != _scope.TokenVersion)
            throw new DomainException("token_version_stale",
                "Your session is no longer valid. Please log in again.");

        return await next();
    }
}
