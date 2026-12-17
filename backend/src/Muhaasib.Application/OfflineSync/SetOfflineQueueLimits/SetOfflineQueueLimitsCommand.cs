using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.OfflineSync.SetOfflineQueueLimits;

public record SetOfflineQueueLimitsCommand(
    OfflineQueueLimitRuleDto Default,
    IReadOnlyList<OfflineQueueScopedLimitDto> Scoped) : IRequest<OfflineQueueLimitsDto>, IRequiresPermission
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
}