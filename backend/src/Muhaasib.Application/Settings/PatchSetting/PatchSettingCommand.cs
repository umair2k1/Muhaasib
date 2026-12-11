using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Settings.PatchSetting;

public record PatchSettingCommand(string Key, string ValueJson, Guid? BranchId = null) : IRequest<Unit>, IRequiresPermission
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
}
