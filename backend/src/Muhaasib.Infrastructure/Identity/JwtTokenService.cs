using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Infrastructure.Identity;

public class JwtTokenService : IJwtTokenService
{
    public const string DevOnlySigningKey = "dev-only-signing-key-change-in-production-min-32-bytes-long!!";
    public const int MinSigningKeyBytes = 32;

    private readonly IConfiguration _config;
    private readonly IBusinessClock _clock;
    private readonly bool _allowInsecureDevKey;

    public JwtTokenService(IConfiguration config, IBusinessClock clock, IHostEnvironment? environment = null)
    {
        _config = config;
        _clock = clock;
        _allowInsecureDevKey = environment is null
            || environment.IsDevelopment()
            || environment.IsEnvironment("Testing");

        if (environment is not null)
        {
            ValidateSigningKey(_config["Jwt:SigningKey"], _allowInsecureDevKey);
        }
    }

    public static string ValidateSigningKey(string? signingKey, bool allowInsecureDevKey)
    {
        if (string.IsNullOrWhiteSpace(signingKey))
        {
            throw new InvalidOperationException("Jwt:SigningKey must be configured.");
        }

        if (!allowInsecureDevKey)
        {
            if (Encoding.UTF8.GetByteCount(signingKey) < MinSigningKeyBytes)
            {
                throw new InvalidOperationException(
                    $"Jwt:SigningKey must be at least {MinSigningKeyBytes} bytes in non-Development/non-Testing environments.");
            }

            if (string.Equals(signingKey, DevOnlySigningKey, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Refusing to start with the committed development Jwt:SigningKey outside Development/Testing environments.");
            }
        }

        return signingKey;
    }

    public (string token, DateTimeOffset expiresAt) IssueAccessToken(
        Guid userId, Guid tenantId, bool allBranches, IEnumerable<Guid> branchIds,
        IEnumerable<string> permissions, int tokenVersion, bool isOwner = false, string? deviceId = null)
    {
        var signingKey = ValidateSigningKey(_config["Jwt:SigningKey"], _allowInsecureDevKey);
        var issuer = _config["Jwt:Issuer"]!;
        var audience = _config["Jwt:Audience"]!;
        var minutes = int.Parse(_config["Jwt:AccessTokenMinutes"] ?? "15");

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new("sub", userId.ToString()),
            new("tenant_id", tenantId.ToString()),
            new("all_branches", allBranches ? "true" : "false"),
            new("is_owner", isOwner ? "true" : "false"),
            new("token_version", tokenVersion.ToString())
        };
        if (!string.IsNullOrWhiteSpace(deviceId))
            claims.Add(new Claim("device_id", deviceId.Trim()));
        if (!allBranches)
            claims.AddRange(branchIds.Select(id => new Claim("branch_id", id.ToString())));
        claims.AddRange(permissions.Select(p => new Claim("perm", p)));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var expires = _clock.UtcNow.AddMinutes(minutes);

        var token = new JwtSecurityToken(issuer, audience, claims,
            expires: expires.UtcDateTime, signingCredentials: creds);
        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }
}
