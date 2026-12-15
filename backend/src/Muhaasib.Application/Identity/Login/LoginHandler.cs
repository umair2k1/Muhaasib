using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Identity.Login;

public class LoginHandler : IRequestHandler<LoginCommand, LoginResult>
{
    private readonly IAppDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly IJwtTokenService _jwt;
    private readonly IRefreshTokenService _refreshTokenService;

    public LoginHandler(IAppDbContext db, IPasswordHasher hasher, IJwtTokenService jwt, IRefreshTokenService refreshTokenService)
    {
        _db = db;
        _hasher = hasher;
        _jwt = jwt;
        _refreshTokenService = refreshTokenService;
    }

    public async Task<LoginResult> Handle(LoginCommand request, CancellationToken ct)
    {
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        // IgnoreQueryFilters: this is the one sanctioned pre-authentication exception noted
        // in P-107 — no IAccessScope exists yet, and tenant is disambiguated explicitly by
        // request.TenantId rather than by an ambient scope.
        var user = await _db.Set<Muhaasib.Domain.Identity.User>().IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.TenantId == request.TenantId && u.Email == normalizedEmail, ct);

        if (user is null || !user.IsActive || !_hasher.Verify(request.Password, user.PasswordHash))
            throw new DomainException("invalid_credentials", "Invalid email or password.");

        var tenant = await _db.Set<Muhaasib.Domain.Tenancy.Tenant>().IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == request.TenantId, ct);
        if (tenant is null || !tenant.IsActive)
            throw new DomainException("tenant_inactive", "This tenant account is not active.");

        var access = await UserAccessLoader.LoadAsync(_db, user.Id, user.TenantId, ct);

        var (token, expiresAt) = _jwt.IssueAccessToken(
            user.Id, user.TenantId, access.AllBranches, access.BranchIds, access.Permissions, user.TokenVersion, access.IsOwner);

        var familyId = Guid.NewGuid();
        var (rawRefreshToken, _) = await _refreshTokenService.IssueAsync(user.TenantId, user.Id, familyId, ct);
        await _db.SaveChangesAsync(ct);

        return new LoginResult(
            token,
            expiresAt,
            user.Id,
            user.DisplayName,
            user.TenantId,
            access.AllBranches,
            access.BranchIds,
            access.Permissions,
            rawRefreshToken,
            access.IsOwner);
    }
}
