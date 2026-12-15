using MediatR;
using Microsoft.Extensions.Caching.Memory;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Platform;

namespace Muhaasib.Application.Devices.RevokeDevice;

public class RevokeDeviceHandler : IRequestHandler<RevokeDeviceCommand, DeviceDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext _clientContext;
    private readonly IAuditWriter _audit;
    private readonly IMemoryCache _cache;
    private readonly DeviceStatusCacheCoordinator? _cacheCoordinator;
    private readonly TransactionPostCommitContext? _postCommit;

    public RevokeDeviceHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IClientRequestContext clientContext,
        IAuditWriter audit,
        IMemoryCache cache,
        DeviceStatusCacheCoordinator? cacheCoordinator = null,
        TransactionPostCommitContext? postCommit = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _clientContext = clientContext;
        _audit = audit;
        _cache = cache;
        _cacheCoordinator = cacheCoordinator;
        _postCommit = postCommit;
    }

    public Task<DeviceDto> Handle(RevokeDeviceCommand request, CancellationToken ct)
        => DeviceDecisionHelper.DecideAsync(
            _db, _scope, _clock, _clientContext, _audit, _cache, _cacheCoordinator, _postCommit,
            request.Id, DeviceDecisionAction.Revoke, null, request.Reason, request.ExpectedRowVersion, ct);
}
