using System.Data;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Realtime;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Infrastructure.Observability;

namespace Muhaasib.Infrastructure.Persistence;

public sealed class TransactionBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private readonly IServiceProvider _services;
    private readonly IAccessScope _scope;
    private readonly ILogger<TransactionBehavior<TRequest, TResponse>> _logger;
    private readonly TokenVersionCacheCoordinator? _tokenVersionCoordinator;
    private readonly DeviceStatusCacheCoordinator? _deviceStatusCoordinator;
    private readonly TransactionPostCommitContext? _postCommit;
    private readonly IOperationContext? _operationContext;
    private readonly IRealtimeEventPublisher? _realtimePublisher;
    private readonly IBusinessClock? _clock;
    private readonly IClientRequestContext? _clientContext;

    public TransactionBehavior(IServiceProvider services, IAccessScope scope,
        ILogger<TransactionBehavior<TRequest, TResponse>> logger,
        TokenVersionCacheCoordinator? tokenVersionCoordinator = null,
        TransactionPostCommitContext? postCommit = null,
        DeviceStatusCacheCoordinator? deviceStatusCoordinator = null,
        IOperationContext? operationContext = null,
        IRealtimeEventPublisher? realtimePublisher = null,
        IBusinessClock? clock = null,
        IClientRequestContext? clientContext = null)
    {
        _services = services;
        _scope = scope;
        _logger = logger;
        _tokenVersionCoordinator = tokenVersionCoordinator;
        _postCommit = postCommit;
        _deviceStatusCoordinator = deviceStatusCoordinator;
        _operationContext = operationContext;
        _realtimePublisher = realtimePublisher;
        _clock = clock;
        _clientContext = clientContext;
    }

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        if (request is IAnonymousTenantRequest anon)
        {
            if (!_scope.IsAuthenticated)
            {
                if (anon.TenantId == Guid.Empty)
                    throw new DomainException("tenant_required", "The tenant could not be determined for this request.");
                _scope.UseAnonymousTenant(anon.TenantId);
            }
        }

        // Requests without any tenant context never touch RLS-protected tables (e.g. tenant lookup by host).
        if (!_scope.HasTenantContext) return await next();

        if (request is INonTransactionalRequest) return await next();

        var isReporting = request is IReportingRequest;
        DbContext db = isReporting
            ? _services.GetRequiredService<ReportingDbContext>()
            : _services.GetRequiredService<MuhaasibDbContext>();

        if (db.Database.CurrentTransaction is not null) return await next(); // nested Send(): join the outer transaction

        if (!isReporting)
        {
            (_operationContext as OperationContext)?.RecordedMovements.Clear();
        }

        if (_postCommit is not null)
        {
            _postCommit.Clear();
            _postCommit.TokenVersionSnapshotEpoch = _scope.IsAuthenticated && _tokenVersionCoordinator is not null
                ? _tokenVersionCoordinator.GetEpoch(_scope.UserId)
                : null;
            _postCommit.DeviceStatusSnapshotEpoch = _scope.IsAuthenticated
                && !string.IsNullOrWhiteSpace(_scope.DeviceId)
                && _deviceStatusCoordinator is not null
                ? (_scope.TenantId, _scope.DeviceId, _deviceStatusCoordinator.GetEpoch(_scope.TenantId, _scope.DeviceId))
                : null;
        }

        var (isolation, readOnly) = request switch
        {
            IReportingRequest => (IsolationLevel.RepeatableRead, true),
            IRepeatableReadRequest => (IsolationLevel.RepeatableRead, true),
            ISerializableRequest => (IsolationLevel.Serializable, false),
            IReadCommittedWriteRequest => (IsolationLevel.ReadCommitted, false),
            IReadOnlyRequest => (IsolationLevel.ReadCommitted, true),
            _ => (IsolationLevel.RepeatableRead, false)
        };

        await using var tx = await db.Database.BeginTransactionAsync(isolation, ct); // interceptor sets app.* here
        MuhaasibDbContext? writeDb = null;
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? writeTx = null;
        if (isReporting)
        {
            writeDb = _services.GetService<MuhaasibDbContext>();
            if (writeDb != null && writeDb.Database.CurrentTransaction is null)
            {
                writeTx = await writeDb.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            }
        }

        var commitAttempted = false;
        try
        {
            if (readOnly) await db.Database.ExecuteSqlRawAsync("SET LOCAL transaction_read_only = on", ct);
            var response = await next();
            commitAttempted = true;
            await tx.CommitAsync(ct);
            if (writeTx != null) await writeTx.CommitAsync(ct);
            try
            {
                _postCommit?.FlushAfterCommit();
            }
            catch (Exception postCommitEx)
            {
                _logger.LogWarning(postCommitEx, "Post-commit cache invalidation callback failed after transaction commit.");
            }
            FlushQueuedRealtimeRefreshes();
            return response;
        }
        catch (Exception ex)
        {
            if (commitAttempted)
            {
                _logger.LogError(ex, "Transaction commit threw ambiguously; post-commit callbacks cleared without guaranteed rollback.");
            }
            if (!isReporting)
            {
                (_operationContext as OperationContext)?.RecordedMovements.Clear();
            }
            if (writeTx != null)
            {
                try { await writeTx.RollbackAsync(CancellationToken.None); }
                catch (Exception rollbackEx)
                {
                    _logger.LogDebug(rollbackEx, "Write transaction rollback after failure was not possible.");
                }
            }
            var rollbackConfirmed = false;
            if (!commitAttempted)
            {
                try
                {
                    await tx.RollbackAsync(CancellationToken.None);
                    rollbackConfirmed = true;
                }
                catch (Exception rollbackEx)
                {
                    _logger.LogDebug(rollbackEx, "Rollback after failure was not possible (transaction already aborted).");
                }
            }
            if (rollbackConfirmed && _postCommit is not null)
            {
                await _postCommit.FlushAfterConfirmedRollbackAsync();
            }
            else
            {
                _postCommit?.Clear();
            }
            db.ChangeTracker.Clear(); // a retry (P-511) must never see entities from the failed attempt
            writeDb?.ChangeTracker.Clear();
            throw;
        }
        finally
        {
            if (_postCommit is not null)
            {
                _postCommit.TokenVersionSnapshotEpoch = null;
                _postCommit.DeviceStatusSnapshotEpoch = null;
            }
            if (writeTx != null) await writeTx.DisposeAsync();
        }
    }

    private void FlushQueuedRealtimeRefreshes()
    {
        if (_postCommit is null || _realtimePublisher is null)
        {
            return;
        }

        var queued = _postCommit.ConsumeRealtimeRefreshes();
        if (queued.Count == 0)
        {
            return;
        }

        var occurredAt = _clock?.UtcNow ?? TimeProvider.System.GetUtcNow();
        var sourceDeviceId = _clientContext is not null
            ? RequestAttribution.ResolveDeviceId(_scope, _clientContext)
            : _scope.DeviceId;

        foreach (var group in queued.GroupBy(x => (x.TenantId, x.BranchId)))
        {
            try
            {
                var scopes = group.Select(x => x.Scope).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
                _realtimePublisher.Publish(group.Key.TenantId, scopes, group.Key.BranchId, sourceDeviceId, occurredAt);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to publish post-commit realtime refresh for tenant {TenantId}.", group.Key.TenantId);
            }
        }
    }
}
