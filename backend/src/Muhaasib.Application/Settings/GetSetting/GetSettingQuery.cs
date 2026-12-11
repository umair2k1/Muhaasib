using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Settings.GetSetting;

public record GetSettingQuery(string Key, Guid? BranchId = null) : IRequest<string?>, IReadOnlyRequest, IRequiresPermission
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
}
