using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Settings.PatchSetting;

public class PatchSettingHandler : IRequestHandler<PatchSettingCommand, Unit>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IAuditWriter _audit;

    public PatchSettingHandler(IAppDbContext db, IAccessScope scope, IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _audit = audit;
    }

    public async Task<Unit> Handle(PatchSettingCommand request, CancellationToken ct)
    {
        var key = request.Key.Trim();
        var valueJson = request.ValueJson;

        string? normalizedCreditLimitMode = null;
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

        return Unit.Value;
    }
}
