using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Identity.Login;
using Muhaasib.Application.Identity.Refresh;
using Muhaasib.Application.Identity;
using Muhaasib.Application.Identity.Logout;
using Muhaasib.Application.Identity.Me;
using Muhaasib.Application.Identity.Password.ChangePassword;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly IMediator _mediator;
    private readonly ITenantResolver _tenantResolver;
    private readonly IBusinessClock _clock;

    public AuthController(IMediator mediator, ITenantResolver tenantResolver, IBusinessClock clock)
    {
        _mediator = mediator;
        _tenantResolver = tenantResolver;
        _clock = clock;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login([FromBody] LoginCommand command, CancellationToken ct)
    {
        if (command.TenantId == Guid.Empty)
        {
            var profile = (Request.Host.HasValue
                    ? await _tenantResolver.ResolveFromHostAsync(Request.Host.Value ?? string.Empty, ct)
                    : null)
                ?? await _tenantResolver.ResolveActiveBusinessAsync(ct);

            if (profile is null || profile.TenantId == Guid.Empty)
            {
                throw new DomainException("tenant_not_found", "No active business could be resolved for this deployment.");
            }

            command = command with { TenantId = profile.TenantId };
        }

        var result = await _mediator.Send(command, ct);

        if (!string.IsNullOrEmpty(result.DenialCode))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                status = 403,
                code = result.DenialCode,
                title = result.DenialMessage,
                deviceId = result.DeviceId,
                enrollmentStatus = result.DeviceStatus
            });
        }

        Response.Cookies.Append("muhaasib_refresh_token", result.RawRefreshToken, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/api/auth",
            Expires = _clock.UtcNow.AddDays(30)
        });

        return Ok(new
        {
            accessToken = result.AccessToken,
            expiresAt = result.ExpiresAt,
            userId = result.UserId,
            displayName = result.DisplayName,
            tenantId = result.TenantId,
            allBranches = result.AllBranches,
            branchIds = result.BranchIds,
            permissions = result.Permissions,
            isOwner = result.IsOwner,
            deviceId = result.DeviceId
        });
    }

    /// <summary>
    /// Quick dev helper to generate a Bearer token with full permissions for testing in Swagger.
    /// </summary>
    [HttpPost("dev-token")]
    [AllowAnonymous]
    public IActionResult GenerateDevToken(
        [FromServices] IHostEnvironment env,
        [FromServices] Muhaasib.Application.Abstractions.IJwtTokenService jwtService,
        [FromQuery] Guid? tenantId = null,
        [FromQuery] Guid? userId = null,
        [FromQuery] Guid? branchId = null)
    {
        if (!env.IsDevelopment())
        {
            return NotFound();
        }
        var tId = tenantId ?? Guid.Parse("11111111-1111-1111-1111-111111111111");
        var uId = userId ?? Guid.Parse("22222222-2222-2222-2222-222222222222");
        var bId = branchId ?? Guid.Parse("33333333-3333-3333-3333-333333333333");

        var allPerms = Muhaasib.Domain.Identity.PermissionCatalog.All;
        var (token, expires) = jwtService.IssueAccessToken(
            uId, tId, allBranches: true, new[] { bId }, allPerms, tokenVersion: 1, isOwner: true, deviceId: "dev-swagger-device");

        return Ok(new
        {
            accessToken = token,
            expiresAt = expires,
            tenantId = tId,
            userId = uId,
            branchId = bId,
            note = "Copy accessToken and click 'Authorize' in Swagger UI. Enter: Bearer <accessToken>"
        });
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    public async Task<IActionResult> Refresh(CancellationToken ct)
    {
        if (!Request.Cookies.TryGetValue("muhaasib_refresh_token", out var rawToken) || string.IsNullOrEmpty(rawToken))
            return Unauthorized(new { code = "missing_refresh_token", message = "No refresh token cookie present." });

        var result = await _mediator.Send(new RefreshCommand(rawToken), ct);

        if (result.ReuseDetected)
        {
            Response.Cookies.Delete("muhaasib_refresh_token", new CookieOptions { Path = "/api/auth" });
            return Unauthorized(new
            {
                code = "refresh_token_reuse_detected",
                message = "This refresh token has already been used. All sessions have been revoked for security. Please log in again."
            });
        }

        Response.Cookies.Append("muhaasib_refresh_token", result.NewRawRefreshToken, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/api/auth",
            Expires = _clock.UtcNow.AddDays(30)
        });

        return Ok(new
        {
            accessToken = result.AccessToken,
            expiresAt = result.ExpiresAt,
            userId = result.UserId,
            displayName = result.DisplayName,
            tenantId = result.TenantId,
            allBranches = result.AllBranches,
            branchIds = result.BranchIds,
            permissions = result.Permissions,
            isOwner = result.IsOwner
        });
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        if (Request.Cookies.TryGetValue("muhaasib_refresh_token", out var rawToken)
            && !string.IsNullOrEmpty(rawToken)
            && RefreshTokenFormat.TryParseTenantId(rawToken, out _))
        {
            await _mediator.Send(new LogoutCommand(rawToken), ct);
        }

        Response.Cookies.Delete("muhaasib_refresh_token", new CookieOptions { Path = "/api/auth" });
        return NoContent();
    }

    [HttpGet("me")]
    public async Task<IActionResult> Me([FromServices] IAccessScope scope, CancellationToken ct)
    {
        if (!scope.IsAuthenticated) return Unauthorized();
        var result = await _mediator.Send(new GetMeQuery(), ct);
        return Ok(new
        {
            userId = result.UserId,
            tenantId = result.TenantId,
            allBranches = result.AllBranches,
            branchIds = result.BranchIds,
            permissions = result.Permissions,
            tokenVersion = result.TokenVersion,
            isOwner = result.IsOwner,
            deviceId = result.DeviceId
        });
    }

    [HttpPost("change-password")]
    [Authorize]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordCommand command, CancellationToken ct)
    {
        await _mediator.Send(command, ct);
        Response.Cookies.Delete("muhaasib_refresh_token", new CookieOptions { Path = "/api/auth" });
        return NoContent();
    }
}
