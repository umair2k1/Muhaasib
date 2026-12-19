using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Settings.SetCreditLimitPolicy;

public class SetCreditLimitPolicyHandler : IRequestHandler<SetCreditLimitPolicyCommand, CreditLimitPolicyDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IAuditWriter _audit;

    public SetCreditLimitPolicyHandler(IAppDbContext db, IAccessScope scope, IAuditWriter audit)
    {
        _db = db;
        _scope = scope;
        _audit = audit;
    }

    public async Task<CreditLimitPolicyDto> Handle(SetCreditLimitPolicyCommand request, CancellationToken ct)
    {
        if (!_scope.IsAuthenticated)
            throw new DomainException("unauthenticated", "Authentication is required.");

        var normalizedMode = CreditLimitBreachMode.Normalize(request.DefaultBreachMode);
        var valueJson = CreditLimitPolicySupport.Serialize(normalizedMode);

        await _db.ExecuteRawSqlAsync(@"
            INSERT INTO settings (tenant_id, branch_id, key, value)
            VALUES ({0}, NULL, {1}, {2}::jsonb)
            ON CONFLICT (tenant_id, branch_id_key, key)
            DO UPDATE SET value = EXCLUDED.value",
            new object[] { _scope.TenantId, CreditLimitPolicySupport.SettingKey, valueJson },
            ct);

        await _audit.WriteAsync(
            branchId: null,
            action: "settings.credit_limit_policy_updated",
            entityType: "Setting",
            entityId: CreditLimitPolicySupport.SettingKey,
            changes: new { defaultBreachMode = normalizedMode },
            ct: ct);

        await _db.SaveChangesAsync(ct);

        return CreditLimitPolicySupport.ToDto(normalizedMode);
    }
}
