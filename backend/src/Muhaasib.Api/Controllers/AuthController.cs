using System.Text.Json.Serialization;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Identity.Login;
using Muhaasib.Application.Identity.Refresh;
using Muhaasib.Application.Identity;
using Muhaasib.Application.Identity.DevToken;
using Muhaasib.Application.Identity.Logout;
using Muhaasib.Application.Identity.Me;
using Muhaasib.Application.Identity.Password.ChangePassword;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    public const string ClientPlatformHeader = "X-Client-Platform";

    private readonly IMediator _mediator;
    private readonly ITenantResolver _tenantResolver;
    private readonly IBusinessClock _clock;

    public AuthController(IMediator mediator, ITenantResolver tenantResolver, IBusinessClock clock)
    {
        _mediator = mediator;
        _tenantResolver = tenantResolver;
        _clock = clock;
    }

    private static bool IsMobileTokenClient(HttpRequest request)
    {
        if (!request.Headers.TryGetValue(ClientPlatformHeader, out var raw))
        {
            return false;
        }

        var value = raw.ToString().Trim();
        return string.Equals(value, "android", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "ios", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "mobile", StringComparison.OrdinalIgnoreCase);
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DeviceDeniedResponse), StatusCodes.Status403Forbidden)]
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
            return StatusCode(StatusCodes.Status403Forbidden, new DeviceDeniedResponse(
                Status: 403,
                Code: result.DenialCode,
                Title: result.DenialMessage ?? "Device enrollment denied.",
                DeviceId: result.DeviceId,
                EnrollmentStatus: result.DeviceStatus));
        }

        var includeBodyRefreshToken = IsMobileTokenClient(Request);
        if (!includeBodyRefreshToken)
        {
            Response.Cookies.Append("muhaasib_refresh_token", result.RawRefreshToken, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Strict,
                Path = "/api/auth",
                Expires = _clock.UtcNow.AddDays(30)
            });
        }

        return Ok(new LoginResponse(
            AccessToken: result.AccessToken,
            ExpiresAt: result.ExpiresAt,
            UserId: result.UserId,
            DisplayName: result.DisplayName,
            TenantId: result.TenantId,
            AllBranches: result.AllBranches,
            BranchIds: result.BranchIds,
            Permissions: result.Permissions,
            IsOwner: result.IsOwner,
            DeviceId: result.DeviceId,
            RefreshToken: includeBodyRefreshToken ? result.RawRefreshToken : null));
    }

    /// <summary>
    /// Quick dev helper to generate a Bearer token with full permissions for testing in Swagger.
    /// </summary>
    [HttpPost("dev-token")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(DevTokenResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GenerateDevToken(
        [FromServices] IHostEnvironment env,
        [FromQuery] Guid? tenantId = null,
        [FromQuery] Guid? userId = null,
        [FromQuery] Guid? branchId = null,
        [FromQuery] string? deviceId = null,
        CancellationToken ct = default)
    {
        if (!env.IsDevelopment())
        {
            return NotFound();
        }
        var tId = tenantId ?? Guid.Parse("11111111-1111-1111-1111-111111111111");
        var uId = userId ?? Guid.Parse("22222222-2222-2222-2222-222222222222");
        var bId = branchId ?? Guid.Parse("33333333-3333-3333-3333-333333333333");

        var result = await _mediator.Send(new IssueDevTokenCommand(tId, uId, bId, deviceId), ct);

        return Ok(new DevTokenResponse(
            AccessToken: result.AccessToken,
            ExpiresAt: result.ExpiresAt,
            TenantId: result.TenantId,
            UserId: result.UserId,
            BranchId: result.BranchId,
            DeviceId: result.DeviceId,
            Note: "Copy accessToken and click 'Authorize' in Swagger UI. Enter: Bearer <accessToken>"));
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting("refresh")]
    [ProducesResponseType(typeof(RefreshResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(AuthErrorResponse), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh(
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RefreshTokenBody? body = null,
        CancellationToken ct = default)
    {
        var bodyToken = string.IsNullOrWhiteSpace(body?.RefreshToken) ? null : body!.RefreshToken.Trim();
        var hasCookie = Request.Cookies.TryGetValue("muhaasib_refresh_token", out var cookieToken)
            && !string.IsNullOrWhiteSpace(cookieToken);
        var rawToken = bodyToken ?? (hasCookie ? cookieToken : null);

        if (string.IsNullOrEmpty(rawToken))
        {
            return Unauthorized(new AuthErrorResponse("missing_refresh_token", "No refresh token cookie or payload present."));
        }

        var result = await _mediator.Send(new RefreshCommand(rawToken), ct);

        if (result.ReuseDetected)
        {
            // Preserve any unrelated browser session cookie when reuse was triggered by a body token.
            if (ShouldClearRefreshCookie(bodyToken, hasCookie, cookieToken))
            {
                Response.Cookies.Delete("muhaasib_refresh_token", new CookieOptions { Path = "/api/auth" });
            }
            return Unauthorized(new AuthErrorResponse(
                "refresh_token_reuse_detected",
                "This refresh token has already been used. All sessions have been revoked for security. Please log in again."));
        }

        var isBodyTokenGrant = bodyToken is not null;
        if (!isBodyTokenGrant)
        {
            Response.Cookies.Append("muhaasib_refresh_token", result.NewRawRefreshToken, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Strict,
                Path = "/api/auth",
                Expires = _clock.UtcNow.AddDays(30)
            });
        }

        return Ok(new RefreshResponse(
            AccessToken: result.AccessToken,
            ExpiresAt: result.ExpiresAt,
            UserId: result.UserId,
            DisplayName: result.DisplayName,
            TenantId: result.TenantId,
            AllBranches: result.AllBranches,
            BranchIds: result.BranchIds,
            Permissions: result.Permissions,
            IsOwner: result.IsOwner,
            DeviceId: result.DeviceId,
            RefreshToken: isBodyTokenGrant ? result.NewRawRefreshToken : null));
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RefreshTokenBody? body = null,
        CancellationToken ct = default)
    {
        var bodyToken = string.IsNullOrWhiteSpace(body?.RefreshToken) ? null : body!.RefreshToken.Trim();
        var hasCookie = Request.Cookies.TryGetValue("muhaasib_refresh_token", out var cookieToken)
            && !string.IsNullOrWhiteSpace(cookieToken);
        var rawToken = bodyToken ?? (hasCookie ? cookieToken : null);

        if (!string.IsNullOrEmpty(rawToken)
            && RefreshTokenFormat.TryParseTenantId(rawToken, out _))
        {
            await _mediator.Send(new LogoutCommand(rawToken), ct);
        }

        // Only clear the browser refresh cookie for cookie-backed logouts or when the body token matches it;
        // a mixed-mode body logout must not discard an unrelated browser cookie without revoking it.
        if (ShouldClearRefreshCookie(bodyToken, hasCookie, cookieToken))
        {
            Response.Cookies.Delete("muhaasib_refresh_token", new CookieOptions { Path = "/api/auth" });
        }
        return NoContent();
    }

    private static bool ShouldClearRefreshCookie(string? bodyToken, bool hasCookie, string? cookieToken) =>
        bodyToken is null || (hasCookie && string.Equals(cookieToken, bodyToken, StringComparison.Ordinal));

    [HttpGet("me")]
    [ProducesResponseType(typeof(MeResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> Me([FromServices] IAccessScope scope, CancellationToken ct)
    {
        if (!scope.IsAuthenticated) return Unauthorized();
        var result = await _mediator.Send(new GetMeQuery(), ct);
        return Ok(result);
    }

    [HttpPost("change-password")]
    [Authorize]
    [EnableRateLimiting("login")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordCommand command, CancellationToken ct)
    {
        await _mediator.Send(command, ct);
        Response.Cookies.Delete("muhaasib_refresh_token", new CookieOptions { Path = "/api/auth" });
        return NoContent();
    }
}

public record RefreshTokenBody(string? RefreshToken = null);

public record LoginResponse(
    string AccessToken,
    DateTimeOffset ExpiresAt,
    Guid UserId,
    string DisplayName,
    Guid TenantId,
    bool AllBranches,
    IReadOnlyList<Guid> BranchIds,
    IReadOnlyList<string> Permissions,
    bool IsOwner,
    string? DeviceId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RefreshToken = null);

public record RefreshResponse(
    string AccessToken,
    DateTimeOffset ExpiresAt,
    Guid UserId,
    string DisplayName,
    Guid TenantId,
    bool AllBranches,
    IReadOnlyList<Guid> BranchIds,
    IReadOnlyList<string> Permissions,
    bool IsOwner,
    string? DeviceId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RefreshToken = null);

public record DeviceDeniedResponse(
    int Status,
    string Code,
    string Title,
    string? DeviceId,
    string? EnrollmentStatus);

public record AuthErrorResponse(string Code, string Message);

public record DevTokenResponse(
    string AccessToken,
    DateTimeOffset ExpiresAt,
    Guid TenantId,
    Guid UserId,
    Guid BranchId,
    string? DeviceId,
    string Note);
