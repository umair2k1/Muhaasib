using MediatR;
using Microsoft.Extensions.Caching.Memory;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Behaviors;
using Muhaasib.Application.Devices;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Devices;

namespace Muhaasib.Application.Identity.Login;

public class LoginHandler : IRequestHandler<LoginCommand, LoginResult>
{
    private readonly IAppDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly IJwtTokenService _jwt;
    private readonly IRefreshTokenService _refreshTokenService;
    private readonly IBusinessClock _clock;
    private readonly IClientRequestContext? _clientContext;
    private readonly ICorrelationContextAccessor? _correlation;
    private readonly IMemoryCache? _cache;
    private readonly DeviceStatusCacheCoordinator? _deviceCoordinator;
    private readonly TransactionPostCommitContext? _postCommit;
    private readonly IAuditWriter? _audit;
    private readonly IOperationContext? _operationContext;

    public LoginHandler(
        IAppDbContext db,
        IPasswordHasher hasher,
        IJwtTokenService jwt,
        IRefreshTokenService refreshTokenService,
        IBusinessClock clock,
        IClientRequestContext? clientContext = null,
        ICorrelationContextAccessor? correlation = null,
        IMemoryCache? cache = null,
        DeviceStatusCacheCoordinator? deviceCoordinator = null,
        TransactionPostCommitContext? postCommit = null,
        IAuditWriter? audit = null,
        IOperationContext? operationContext = null)
    {
        _db = db;
        _hasher = hasher;
        _jwt = jwt;
        _refreshTokenService = refreshTokenService;
        _clock = clock;
        _clientContext = clientContext;
        _correlation = correlation;
        _cache = cache;
        _deviceCoordinator = deviceCoordinator;
        _postCommit = postCommit;
        _audit = audit;
        _operationContext = operationContext;
    }

    public async Task<LoginResult> Handle(LoginCommand request, CancellationToken ct)
    {
        var deviceId = DeviceEnrollmentHelper.ResolveDeviceId(request.DeviceId, _clientContext);
        var (user, access) = await DeviceEnrollmentHelper.AuthenticateAsync(
            _db, _hasher, request.TenantId, request.Email, request.Password, ct);

        var (device, _) = await DeviceEnrollmentHelper.EnsureEnrolledOrBootstrapAsync(
            _db,
            user,
            access,
            deviceId,
            request.DeviceName,
            request.Platform,
            _clock.UtcNow,
            _correlation?.CorrelationId,
            allowReRequestRejected: false,
            ct,
            _cache,
            _deviceCoordinator,
            _postCommit,
            RequestAttribution.ResolveOperationId(_operationContext, _clientContext));

        if (device.Status != DeviceStatus.Approved)
        {
            var (code, message) = device.Status switch
            {
                DeviceStatus.Pending => ("device_pending_approval", "This device is awaiting owner approval before it can sign in."),
                DeviceStatus.Rejected => ("device_rejected", "This device's enrollment request was rejected by an owner."),
                _ => ("device_revoked", "This device has been revoked by an owner and cannot sign in.")
            };

            if (_audit is not null)
            {
                await _audit.WriteForActorAsync(
                    user.TenantId,
                    branchId: null,
                    user.Id,
                    device.DeviceId,
                    "auth.login.denied",
                    "User",
                    user.Id.ToString(),
                    new { device.DeviceId, device.Status, DenialCode = code },
                    ct);
            }

            await _db.SaveChangesAsync(ct);

            return new LoginResult(
                string.Empty,
                DateTimeOffset.MinValue,
                user.Id,
                user.DisplayName,
                user.TenantId,
                false,
                Array.Empty<Guid>(),
                Array.Empty<string>(),
                string.Empty,
                IsOwner: false,
                DeviceId: device.DeviceId,
                DenialCode: code,
                DenialMessage: message,
                DeviceStatus: device.Status);
        }

        var (token, expiresAt) = _jwt.IssueAccessToken(
            user.Id, user.TenantId, access.AllBranches, access.BranchIds, access.Permissions, user.TokenVersion, access.IsOwner, device.DeviceId);

        var familyId = Guid.NewGuid();
        var (rawRefreshToken, _) = await _refreshTokenService.IssueAsync(user.TenantId, user.Id, familyId, ct, device.DeviceId);
        if (_audit is not null)
        {
            await _audit.WriteForActorAsync(
                user.TenantId,
                branchId: null,
                user.Id,
                device.DeviceId,
                "auth.login",
                "User",
                user.Id.ToString(),
                new { device.DeviceId, access.IsOwner, user.TokenVersion },
                ct);
        }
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
            access.IsOwner,
            DeviceId: device.DeviceId,
            DeviceStatus: device.Status);
    }
}
