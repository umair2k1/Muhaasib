using MediatR;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Platform.LogoUpload;

public record UploadLogoCommand(byte[] FileBytes, string DeclaredContentType)
    : IRequest<UploadLogoResult>, IHighImpactOperation, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "tenant.logo.upload";
    public bool IdempotencyRequired => false;
}

public record UploadLogoResult(string LogoUrl);
