using MediatR;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Application.Identity.Logout;

public record LogoutCommand(string RawRefreshToken) : IRequest, IAnonymousTenantRequest
{
    public Guid TenantId => RefreshTokenFormat.TryParseTenantId(RawRefreshToken, out var t) ? t : Guid.Empty;
}
