using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Devices;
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
    private readonly IClientRequestContext? _clientContext;
    private readonly DeviceStatusCacheCoordinator? _deviceCoordinator;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);

    public TokenVersionBehavior(
        IAccessScope scope,
        IAppDbContext db,
        IMemoryCache cache,
        TokenVersionCacheCoordinator? coordinator = null,
        TransactionPostCommitContext? postCommit = null,
        IClientRequestContext? clientContext = null,
        DeviceStatusCacheCoordinator? deviceCoordinator = null)
    {
        _scope = scope;
        _db = db;
        _cache = cache;
        _coordinator = coordinator;
        _postCommit = postCommit;
        _clientContext = clientContext;
        _deviceCoordinator = deviceCoordinator;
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

        await EnsureDeviceApprovedAsync(cancellationToken);

        return await next();
    }

    private async Task EnsureDeviceApprovedAsync(CancellationToken cancellationToken)
    {
        var tokenDeviceId = _scope.DeviceId;
        if (string.IsNullOrWhiteSpace(tokenDeviceId))
        {
            throw new DomainException("device_not_approved",
                "Your session is not bound to an approved device. Please log in again.");
        }

        if (!string.IsNullOrWhiteSpace(_clientContext?.DeviceId)
            && !string.Equals(_clientContext.DeviceId, tokenDeviceId, StringComparison.Ordinal))
        {
            throw new DomainException("device_mismatch",
                "Your session does not match the presenting device. Please log in again.");
        }

        var deviceCacheKey = DeviceStatusCacheCoordinator.CacheKey(_scope.TenantId, tokenDeviceId);
        if (!_cache.TryGetValue(deviceCacheKey, out string? currentStatus))
        {
            var snapshotEpoch = _postCommit?.DeviceStatusSnapshotEpoch;
            var expectedEpoch = snapshotEpoch.HasValue
                && snapshotEpoch.Value.TenantId == _scope.TenantId
                && string.Equals(snapshotEpoch.Value.DeviceId, tokenDeviceId, StringComparison.Ordinal)
                ? snapshotEpoch.Value.Epoch
                : _deviceCoordinator?.GetEpoch(_scope.TenantId, tokenDeviceId) ?? 0L;

            currentStatus = await _db.Set<Device>().IgnoreQueryFilters()
                .Where(d => d.TenantId == _scope.TenantId && d.DeviceId == tokenDeviceId)
                .Select(d => d.Status)
                .FirstOrDefaultAsync(cancellationToken);

            if (_deviceCoordinator is not null)
            {
                _deviceCoordinator.TrySetCached(_scope.TenantId, tokenDeviceId, currentStatus, expectedEpoch, _cache, CacheTtl);
            }
            else
            {
                _cache.Set(deviceCacheKey, currentStatus, CacheTtl);
            }
        }

        if (!string.Equals(currentStatus, DeviceStatus.Approved, StringComparison.Ordinal))
        {
            throw new DomainException("device_revoked",
                "This device has been revoked or is not approved. Please enroll and log in again.");
        }
    }
}
