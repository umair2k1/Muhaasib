using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using Muhaasib.Application.Abstractions;

namespace Muhaasib.Infrastructure.Identity;

public class JwtTokenService : IJwtTokenService
{
    private readonly IConfiguration _config;
    private readonly IBusinessClock _clock;

    public JwtTokenService(IConfiguration config, IBusinessClock clock)
    {
        _config = config;
        _clock = clock;
    }

    public (string token, DateTimeOffset expiresAt) IssueAccessToken(
        Guid userId, Guid tenantId, bool allBranches, IEnumerable<Guid> branchIds,
        IEnumerable<string> permissions, int tokenVersion, bool isOwner = false, string? deviceId = null)
    {
        // Note: Production deployment must source Jwt:SigningKey from a cloud secret manager (Plan §14.4).
        var signingKey = _config["Jwt:SigningKey"]!;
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
