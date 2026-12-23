using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;

namespace Muhaasib.Application.Behaviors;

/// <summary>
/// Generic per-key epoch coordinator preventing overlapping pre-commit requests from repopulating
/// IMemoryCache with stale values after a concurrent state-changing transaction commits.
/// </summary>
public sealed class EpochCacheCoordinator<TKey, TValue> where TKey : notnull
{
    private sealed class KeyEpochState
    {
        public readonly object SyncRoot = new();
        public long Epoch;
    }

    private readonly ConcurrentDictionary<TKey, KeyEpochState> _states = new();
    private readonly Func<TKey, string> _cacheKeyFactory;

    public EpochCacheCoordinator(Func<TKey, string> cacheKeyFactory)
    {
        _cacheKeyFactory = cacheKeyFactory;
    }

    public long GetEpoch(TKey key)
    {
        var state = _states.GetOrAdd(key, _ => new KeyEpochState());
        lock (state.SyncRoot)
        {
            return state.Epoch;
        }
    }

    public void Invalidate(TKey key, IMemoryCache cache)
    {
        var state = _states.GetOrAdd(key, _ => new KeyEpochState());
        lock (state.SyncRoot)
        {
            state.Epoch++;
            cache.Remove(_cacheKeyFactory(key));
        }
    }

    public bool TrySetCached(TKey key, TValue value, long expectedEpoch, IMemoryCache cache, TimeSpan ttl)
    {
        var state = _states.GetOrAdd(key, _ => new KeyEpochState());
        lock (state.SyncRoot)
        {
            if (state.Epoch != expectedEpoch)
                return false;

            cache.Set(_cacheKeyFactory(key), value, ttl);
            return true;
        }
    }

    public void InvalidateAfterCommit(TransactionPostCommitContext? postCommit, IMemoryCache cache, TKey key)
    {
        if (postCommit is not null)
        {
            postCommit.Enqueue(() => Invalidate(key, cache));
        }
        else
        {
            cache.Remove(_cacheKeyFactory(key));
        }
    }
}

/// <summary>
/// Coordinates per-user token-version cache invalidation epochs across transactions so an overlapping
/// pre-commit request can never repopulate the cache with a stale version after revocation commits.
/// </summary>
public sealed class TokenVersionCacheCoordinator
{
    private readonly EpochCacheCoordinator<Guid, int?> _inner = new(CacheKey);
    private Action<Guid>? _invalidationListener;

    public long GetEpoch(Guid userId) => _inner.GetEpoch(userId);

    public void SetInvalidationListener(Action<Guid>? listener) => _invalidationListener = listener;

    public void Invalidate(Guid userId, IMemoryCache cache)
    {
        _inner.Invalidate(userId, cache);
        _invalidationListener?.Invoke(userId);
    }

    public bool TrySetCached(Guid userId, int? version, long expectedEpoch, IMemoryCache cache, TimeSpan ttl)
        => _inner.TrySetCached(userId, version, expectedEpoch, cache, ttl);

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
/// Coordinates per-device status cache invalidation epochs across transactions so an overlapping
/// pre-commit request can never repopulate the cache with "Approved" after device revocation commits.
/// </summary>
public sealed class DeviceStatusCacheCoordinator
{
    private readonly EpochCacheCoordinator<(Guid TenantId, string DeviceId), string?> _inner =
        new(k => CacheKey(k.TenantId, k.DeviceId));
    private Action<Guid, string>? _invalidationListener;

    public long GetEpoch(Guid tenantId, string deviceId) => _inner.GetEpoch((tenantId, deviceId));

    public void SetInvalidationListener(Action<Guid, string>? listener) => _invalidationListener = listener;

    public void Invalidate(Guid tenantId, string deviceId, IMemoryCache cache)
    {
        _inner.Invalidate((tenantId, deviceId), cache);
        _invalidationListener?.Invoke(tenantId, deviceId);
    }

    public bool TrySetCached(Guid tenantId, string deviceId, string? status, long expectedEpoch, IMemoryCache cache, TimeSpan ttl)
        => _inner.TrySetCached((tenantId, deviceId), status, expectedEpoch, cache, ttl);

    public static string CacheKey(Guid tenantId, string deviceId) => $"device_status:{tenantId}:{deviceId}";

    public static void InvalidateAfterCommit(
        TransactionPostCommitContext? postCommit,
        DeviceStatusCacheCoordinator? coordinator,
        IMemoryCache cache,
        Guid tenantId,
        string deviceId)
    {
        if (postCommit is not null && coordinator is not null)
        {
            postCommit.Enqueue(() => coordinator.Invalidate(tenantId, deviceId, cache));
        }
        else
        {
            cache.Remove(CacheKey(tenantId, deviceId));
        }
    }
}

/// <summary>
/// Scoped per-request/per-transaction coordinator capturing pre-transaction cache epochs
/// and queuing cache invalidations to execute strictly after TransactionBehavior commits.
/// </summary>
public sealed class TransactionPostCommitContext
{
    private readonly List<Action> _callbacks = new();
    private readonly List<Func<Task>> _rollbackCallbacks = new();
    private readonly List<(Guid TenantId, string Scope, Guid? BranchId)> _realtimeRefreshes = new();

    public long? TokenVersionSnapshotEpoch { get; set; }
    public (Guid TenantId, string DeviceId, long Epoch)? DeviceStatusSnapshotEpoch { get; set; }

    public void Enqueue(Action callback) => _callbacks.Add(callback);

    /// <summary>
    /// Queues a display-trigger refresh hint for raw-SQL writes bypassed by EF change tracking.
    /// Published strictly after TransactionBehavior commits.
    /// </summary>
    public void EnqueueRealtimeRefresh(Guid tenantId, string scope, Guid? branchId = null)
    {
        if (tenantId != Guid.Empty && !string.IsNullOrWhiteSpace(scope))
        {
            _realtimeRefreshes.Add((tenantId, scope.Trim(), branchId));
        }
    }

    public IReadOnlyList<(Guid TenantId, string Scope, Guid? BranchId)> ConsumeRealtimeRefreshes()
    {
        if (_realtimeRefreshes.Count == 0)
        {
            return Array.Empty<(Guid, string, Guid?)>();
        }

        var copy = _realtimeRefreshes.ToArray();
        _realtimeRefreshes.Clear();
        return copy;
    }

    /// <summary>
    /// Registers an asynchronous compensation callback (e.g. deleting an uncommitted S3 blob)
    /// that executes strictly when TransactionBehavior confirms a rollback before commit is attempted.
    /// </summary>
    public void EnqueueRollback(Func<Task> callback) => _rollbackCallbacks.Add(callback);

    public void FlushAfterCommit()
    {
        var pending = _callbacks.ToArray();
        _callbacks.Clear();
        _rollbackCallbacks.Clear();
        foreach (var callback in pending)
        {
            callback();
        }
    }

    public async Task FlushAfterConfirmedRollbackAsync()
    {
        var pending = _rollbackCallbacks.ToArray();
        _callbacks.Clear();
        _rollbackCallbacks.Clear();
        _realtimeRefreshes.Clear();
        foreach (var callback in pending)
        {
            try
            {
                await callback();
            }
            catch
            {
                // Best-effort cleanup must never mask the original transaction failure.
            }
        }
    }

    public void Clear()
    {
        _callbacks.Clear();
        _rollbackCallbacks.Clear();
        _realtimeRefreshes.Clear();
    }
}
