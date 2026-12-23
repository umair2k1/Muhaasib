using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Identity;
using Muhaasib.Application.Platform;
using Muhaasib.Application.Realtime;
using Muhaasib.Application.Savings;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Savings;

namespace Muhaasib.Application.Settings.PatchSetting;

public class PatchSettingHandler : IRequestHandler<PatchSettingCommand, Unit>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IAuditWriter _audit;
    private readonly TransactionPostCommitContext? _postCommit;

    public PatchSettingHandler(
        IAppDbContext db,
        IAccessScope scope,
        IAuditWriter audit,
        TransactionPostCommitContext? postCommit = null)
    {
        _db = db;
        _scope = scope;
        _audit = audit;
        _postCommit = postCommit;
    }

    public async Task<Unit> Handle(PatchSettingCommand request, CancellationToken ct)
    {
        var key = request.Key.Trim();
        var valueJson = request.ValueJson;

        string? normalizedCreditLimitMode = null;
        SavingsSchemePolicyDto? normalizedSavingsPolicy = null;
        if (string.Equals(key, CreditLimitPolicySupport.SettingKey, StringComparison.OrdinalIgnoreCase))
        {
            if (request.BranchId.HasValue)
            {
                throw new DomainValidationException(
                    "invalid_credit_limit_policy",
                    "Credit limit policy is tenant-wide and cannot be scoped to a branch.");
            }

            normalizedCreditLimitMode = CreditLimitPolicySupport.ParseAndValidateJson(valueJson, isStored: false);
            key = CreditLimitPolicySupport.SettingKey;
            valueJson = CreditLimitPolicySupport.Serialize(normalizedCreditLimitMode);
        }
        else if (string.Equals(key, SavingsLimits.SettingsKey, StringComparison.OrdinalIgnoreCase))
        {
            if (!_scope.IsAuthenticated || !await UserAccessLoader.IsLiveOwnerAsync(_db, _scope.TenantId, _scope.UserId, ct))
            {
                throw new DomainException(
                    "forbidden",
                    "Only an owner can update savings scheme policy settings.");
            }
            if (request.BranchId.HasValue)
            {
                throw new DomainValidationException(
                    "invalid_savings_policy",
                    "Savings scheme policy is tenant-wide and cannot be scoped to a branch.");
            }

            normalizedSavingsPolicy = SavingsHelper.ParseAndValidatePolicyJson(valueJson);
            key = SavingsLimits.SettingsKey;
            valueJson = SavingsHelper.SerializePolicy(normalizedSavingsPolicy);
        }

        if (request.BranchId == null)
        {
            await _db.ExecuteRawSqlAsync(@"
                INSERT INTO settings (tenant_id, branch_id, key, value)
                VALUES ({0}, NULL, {1}, {2}::jsonb)
                ON CONFLICT (tenant_id, branch_id_key, key)
                DO UPDATE SET value = EXCLUDED.value",
                new object[] { _scope.TenantId, key, valueJson },
                ct);
        }
        else
        {
            await _db.ExecuteRawSqlAsync(@"
                INSERT INTO settings (tenant_id, branch_id, key, value)
                VALUES ({0}, {1}, {2}, {3}::jsonb)
                ON CONFLICT (tenant_id, branch_id_key, key)
                DO UPDATE SET value = EXCLUDED.value",
                new object[] { _scope.TenantId, request.BranchId.Value, key, valueJson },
                ct);
        }

        _postCommit?.EnqueueRealtimeRefresh(_scope.TenantId, RealtimeEventScopes.Settings, request.BranchId);

        if (normalizedCreditLimitMode is not null)
        {
            await _audit.WriteAsync(
                branchId: null,
                action: "settings.credit_limit_policy_updated",
                entityType: "Setting",
                entityId: key,
                changes: new { defaultBreachMode = normalizedCreditLimitMode },
                ct: ct);
            await _db.SaveChangesAsync(ct);
        }
        else if (normalizedSavingsPolicy is not null)
        {
            await _audit.WriteAsync(
                branchId: null,
                action: "savings.policy_updated",
                entityType: "Setting",
                entityId: key,
                changes: normalizedSavingsPolicy,
                ct: ct);
            await _db.SaveChangesAsync(ct);
        }

        return Unit.Value;
    }
}
