using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Customers;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Settings.SetCreditLimitPolicy;

public record SetCreditLimitPolicyCommand(string DefaultBreachMode)
    : IRequest<CreditLimitPolicyDto>, IRequiresPermission
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
}
