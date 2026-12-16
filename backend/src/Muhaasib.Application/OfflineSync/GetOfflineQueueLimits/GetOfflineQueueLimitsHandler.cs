using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.OfflineSync.GetOfflineQueueLimits;

public class GetOfflineQueueLimitsHandler : IRequestHandler<GetOfflineQueueLimitsQuery, OfflineQueueLimitsDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IClientRequestContext _clientContext;

    public GetOfflineQueueLimitsHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBranchContext branchContext,
        IClientRequestContext clientContext)
    {
        _db = db;
        _scope = scope;
        _branchContext = branchContext;
        _clientContext = clientContext;
    }

    public async Task<OfflineQueueLimitsDto> Handle(GetOfflineQueueLimitsQuery request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        var branchId = request.BranchId ?? _branchContext.CurrentBranchId;
        if (branchId.HasValue && !_scope.HasBranchAccess(branchId.Value))
            throw new DomainException("forbidden", "You do not have access to the specified location.");

        var config = await OfflineQueueLimitsSupport.LoadConfigAsync(_db, _scope.TenantId, ct);
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var (effective, effectiveScope) = OfflineQueueLimitsSupport.ResolveEffective(
            config, branchId, deviceId, _scope.UserId);

        return new OfflineQueueLimitsDto(config.Default, config.Scoped, effective, effectiveScope);
    }
}