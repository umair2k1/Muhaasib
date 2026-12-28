using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Identity.Refresh;

public class RefreshHandler : IRequestHandler<RefreshCommand, RefreshResult>
{
    private readonly IAppDbContext _db;
    private readonly IRefreshTokenService _refreshTokenService;
    private readonly IJwtTokenService _jwt;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly IAuditWriter? _audit;
    private readonly IMemoryCache? _cache;
    private readonly TokenVersionCacheCoordinator? _tokenVersionCoordinator;
    private readonly TransactionPostCommitContext? _postCommit;

    public RefreshHandler(
        IAppDbContext db,
        IRefreshTokenService refreshTokenService,
        IJwtTokenService jwt,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null,
        IAuditWriter? audit = null,
        IMemoryCache? cache = null,
        TokenVersionCacheCoordinator? tokenVersionCoordinator = null,
        TransactionPostCommitContext? postCommit = null)
    {
        _db = db;
        _refreshTokenService = refreshTokenService;
        _jwt = jwt;
        _clock = clock;
        _clientContext = clientContext;
        _audit = audit;
        _cache = cache;
        _tokenVersionCoordinator = tokenVersionCoordinator;
        _postCommit = postCommit;
    }

    public async Task<RefreshResult> Handle(RefreshCommand request, CancellationToken ct)
    {
        var hash = RefreshTokenFormat.Hash(request.RawRefreshToken);
        var token = await _db.Set<RefreshToken>().IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.TokenHash == hash, ct);

        if (token is null)
            throw new DomainException("invalid_refresh_token", "Refresh token is invalid.");

        var user = await _db.Set<Muhaasib.Domain.Identity.User>().IgnoreQueryFilters()
            .FirstAsync(u => u.Id == token.UserId, ct);

        if (string.IsNullOrWhiteSpace(token.DeviceId))
        {
            throw new DomainException("device_not_approved",
                "This refresh token is not bound to an approved device. Please log in again.");
        }

        if (!string.IsNullOrWhiteSpace(_clientContext?.DeviceId)
            && !string.Equals(_clientContext.DeviceId, token.DeviceId, StringComparison.Ordinal))
        {
            throw new DomainException("device_mismatch", "Refresh token does not match the presenting device.");
        }

        var deviceStatus = await _db.Set<Device>().IgnoreQueryFilters()
            .AsNoTracking()
            .Where(d => d.TenantId == user.TenantId && d.DeviceId == token.DeviceId)
            .Select(d => d.Status)
            .FirstOrDefaultAsync(ct);

        if (!string.Equals(deviceStatus, DeviceStatus.Approved, StringComparison.Ordinal))
        {
            throw new DomainException("device_revoked", "This device has been revoked or is not approved. Please log in again.");
        }

        if (token.IsRevoked)
        {
            if (token.ReplacedByTokenId is null)
            {
                // Explicitly logged-out or revoked terminal token (never rotated): reject without bumping
                // TokenVersion across unrelated sessions.
                throw new DomainException("invalid_refresh_token", "Refresh token has been revoked.");
            }

            // THEFT / REPLAY DETECTED: this token was already rotated once before on an approved
            // device. Revoke the ENTIRE family and bump the user's token_version so all active
            // access tokens are invalidated on next stale-check (P-307).
            var family = await _db.Set<RefreshToken>().IgnoreQueryFilters()
                .Where(t => t.FamilyId == token.FamilyId).ToListAsync(ct);
            foreach (var t in family) t.Revoke();
            user.BumpTokenVersion();
            if (_cache is not null)
            {
                TokenVersionCacheCoordinator.InvalidateAfterCommit(_postCommit, _tokenVersionCoordinator, _cache, user.Id);
            }
            if (_audit is not null)
            {
                await _audit.WriteForActorAsync(
                    user.TenantId,
                    branchId: null,
                    user.Id,
                    token.DeviceId,
                    "auth.refresh.reuse_detected",
                    "User",
                    user.Id.ToString(),
                    new { token.FamilyId, token.DeviceId, ReuseDetected = true },
                    ct);
            }
            await _db.SaveChangesAsync(ct);

            return new RefreshResult(
                string.Empty,
                DateTimeOffset.MinValue,
                string.Empty,
                user.Id,
                user.DisplayName,
                user.TenantId,
                false,
                Array.Empty<Guid>(),
                Array.Empty<string>(),
                ReuseDetected: true);
        }

        if (token.IsExpired(_clock.UtcNow))
            throw new DomainException("refresh_token_expired", "Refresh token has expired. Please log in again.");

        if (!user.IsActive)
            throw new DomainException("invalid_refresh_token", "Refresh token is invalid.");

        var access = await UserAccessLoader.LoadAsync(_db, user.Id, user.TenantId, ct);

        // Rotate: issue a new refresh token in the SAME family, mark the presented one as
        // rotated-into it.
        var (newRawToken, newRecord) = await _refreshTokenService.IssueAsync(user.TenantId, user.Id, token.FamilyId, ct, token.DeviceId);
        await _db.SaveChangesAsync(ct); // ensure newRecord has its Id assigned before linking
        token.RotateTo(newRecord.Id);
        if (_audit is not null)
        {
            await _audit.WriteForActorAsync(
                user.TenantId,
                branchId: null,
                user.Id,
                token.DeviceId,
                "auth.refresh",
                "User",
                user.Id.ToString(),
                new { token.FamilyId, token.DeviceId },
                ct);
        }
        await _db.SaveChangesAsync(ct);

        var (accessToken, expiresAt) = _jwt.IssueAccessToken(
            user.Id, user.TenantId, access.AllBranches, access.BranchIds, access.Permissions, user.TokenVersion, access.IsOwner, token.DeviceId);

        return new RefreshResult(
            accessToken,
            expiresAt,
            newRawToken,
            user.Id,
            user.DisplayName,
            user.TenantId,
            access.AllBranches,
            access.BranchIds,
            access.Permissions,
            ReuseDetected: false,
            IsOwner: access.IsOwner,
            DeviceId: token.DeviceId);
    }
}
