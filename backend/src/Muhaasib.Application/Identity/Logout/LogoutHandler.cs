using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Identity.Logout;

public class LogoutHandler : IRequestHandler<LogoutCommand>
{
    private readonly IAppDbContext _db;
    private readonly IAuditWriter? _audit;
    private readonly IClientRequestContext? _clientContext;

    public LogoutHandler(
        IAppDbContext db,
        IAuditWriter? audit = null,
        IClientRequestContext? clientContext = null)
    {
        _db = db;
        _audit = audit;
        _clientContext = clientContext;
    }

    public async Task Handle(LogoutCommand request, CancellationToken ct)
    {
        var hash = RefreshTokenFormat.Hash(request.RawRefreshToken);
        var token = await _db.Set<RefreshToken>().IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is not null)
        {
            token.Revoke(); // idempotent: if already revoked or not found, logout still "succeeds"
            if (_audit is not null)
            {
                var tenantId = request.TenantId != Guid.Empty
                    ? request.TenantId
                    : await _db.Set<User>().IgnoreQueryFilters()
                        .Where(u => u.Id == token.UserId)
                        .Select(u => u.TenantId)
                        .FirstOrDefaultAsync(ct);

                if (tenantId != Guid.Empty)
                {
                    var deviceId = token.DeviceId ?? _clientContext?.DeviceId;
                    await _audit.WriteForActorAsync(
                        tenantId,
                        branchId: null,
                        token.UserId,
                        deviceId,
                        "auth.logout",
                        "User",
                        token.UserId.ToString(),
                        new { token.FamilyId, DeviceId = deviceId },
                        ct);
                }
            }
        }
        await _db.SaveChangesAsync(ct);
    }
}
