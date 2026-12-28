using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Settings.SetCreditLimitPolicy;

public record SetCreditLimitPolicyCommand(string DefaultBreachMode)
    : IRequest<CreditLimitPolicyDto>, IHighImpactOperation, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "settings.credit_limit_policy.set";
    public bool IdempotencyRequired => false;
}
