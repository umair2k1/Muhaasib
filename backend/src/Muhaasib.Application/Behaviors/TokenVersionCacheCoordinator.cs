using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;

namespace Muhaasib.Application.Behaviors;

/// <summary>
/// Coordinates per-user token-version cache invalidation epochs across transactions so an overlapping
/// pre-commit request can never repopulate the cache with a stale version after revocation commits.
/// </summary>
public sealed class TokenVersionCacheCoordinator
{
    private sealed class UserEpochState
    {
        public readonly object SyncRoot = new();
        public long Epoch;
    }

    private readonly ConcurrentDictionary<Guid, UserEpochState> _states = new();

    public long GetEpoch(Guid userId)
    {
        var state = _states.GetOrAdd(userId, _ => new UserEpochState());
        lock (state.SyncRoot)
        {
            return state.Epoch;
        }
    }

    public void Invalidate(Guid userId, IMemoryCache cache)
    {
        var state = _states.GetOrAdd(userId, _ => new UserEpochState());
        lock (state.SyncRoot)
        {
            state.Epoch++;
            cache.Remove(CacheKey(userId));
        }
    }

    public bool TrySetCached(Guid userId, int? version, long expectedEpoch, IMemoryCache cache, TimeSpan ttl)
    {
        var state = _states.GetOrAdd(userId, _ => new UserEpochState());
        lock (state.SyncRoot)
        {
            if (state.Epoch != expectedEpoch)
                return false;

            cache.Set(CacheKey(userId), version, ttl);
            return true;
        }
    }

    public static string CacheKey(Guid userId) => $"token_version:{userId}";

    public static void InvalidateAfterCommit(
        TransactionPostCommitContext? postCommit,
        TokenVersionCacheCoordinator? coordinator,
        IMemoryCache cache,
        Guid userId)
    {
        if (postCommit is not null && coordinator is not null)
        {
            postCommit.Enqueue(() => coordinator.Invalidate(userId, cache));
        }
        else
        {
            cache.Remove(CacheKey(userId));
        }
    }
}

/// <summary>
/// Scoped per-request/per-transaction coordinator capturing the pre-transaction token-version epoch
/// and queuing cache invalidations to execute strictly after TransactionBehavior commits.
/// </summary>
public sealed class TransactionPostCommitContext
{
    private readonly List<Action> _callbacks = new();

    public long? TokenVersionSnapshotEpoch { get; set; }

    public void Enqueue(Action callback) => _callbacks.Add(callback);

    public void FlushAfterCommit()
    {
        var pending = _callbacks.ToArray();
        _callbacks.Clear();
        foreach (var callback in pending)
        {
            callback();
        }
    }

    public void Clear() => _callbacks.Clear();
}
