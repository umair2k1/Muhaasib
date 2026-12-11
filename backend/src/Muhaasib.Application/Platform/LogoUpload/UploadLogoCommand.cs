using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Platform.LogoUpload;

public record UploadLogoCommand(byte[] FileBytes, string DeclaredContentType) : IRequest<UploadLogoResult>, IRequiresPermission
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
}

public record UploadLogoResult(string LogoUrl);
