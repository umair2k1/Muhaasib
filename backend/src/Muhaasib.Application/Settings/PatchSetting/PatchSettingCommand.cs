using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Settings.PatchSetting;

public record PatchSettingCommand(string Key, string ValueJson, Guid? BranchId = null)
    : IRequest<Unit>, IHighImpactOperation, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => $"settings.patch:{Key?.Trim().ToLowerInvariant()}";
    public bool IdempotencyRequired => false;
}
