using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Tenancy;

namespace Muhaasib.Application.OfflineSync.SetOfflineQueueLimits;

public class SetOfflineQueueLimitsHandler : IRequestHandler<SetOfflineQueueLimitsCommand, OfflineQueueLimitsDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBranchContext _branchContext;
    private readonly IClientRequestContext _clientContext;

    public SetOfflineQueueLimitsHandler(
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

    public async Task<OfflineQueueLimitsDto> Handle(SetOfflineQueueLimitsCommand request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        var config = OfflineQueueLimitsSupport.ValidateAndNormalize(request.Default, request.Scoped);

        foreach (var rule in config.Scoped)
        {
            if (rule.Scope != OfflineQueueLimitScopes.Shop || rule.ScopeId is null) continue;
            var shopId = Guid.Parse(rule.ScopeId);
            var exists = await _db.Set<Branch>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(b => b.TenantId == _scope.TenantId && b.Id == shopId, ct);
            if (!exists)
                throw new DomainValidationException(
                    "invalid_offline_queue_limits",
                    "Shop scope references branch '" + rule.ScopeId + "' which was not found.");
        }

        var valueJson = OfflineQueueLimitsSupport.Serialize(config);
        await _db.ExecuteRawSqlAsync(@"
            INSERT INTO settings (tenant_id, branch_id, key, value)
            VALUES ({0}, NULL, {1}, {2}::jsonb)
            ON CONFLICT (tenant_id, branch_id_key, key)
            DO UPDATE SET value = EXCLUDED.value",
            new object[] { _scope.TenantId, OfflineQueueLimitsSupport.SettingKey, valueJson },
            ct);

        var branchId = _branchContext.CurrentBranchId;
        var deviceId = RequestAttribution.ResolveDeviceId(_scope, _clientContext);
        var (effective, effectiveScope) = OfflineQueueLimitsSupport.ResolveEffective(
            config, branchId, deviceId, _scope.UserId);

        return new OfflineQueueLimitsDto(config.Default, config.Scoped, effective, effectiveScope);
    }
}