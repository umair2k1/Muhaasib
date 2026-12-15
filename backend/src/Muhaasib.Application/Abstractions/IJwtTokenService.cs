namespace Muhaasib.Application.Abstractions;

public interface IJwtTokenService
{
    (string token, DateTimeOffset expiresAt) IssueAccessToken(
        Guid userId, Guid tenantId, bool allBranches, IEnumerable<Guid> branchIds,
        IEnumerable<string> permissions, int tokenVersion, bool isOwner = false, string? deviceId = null);
}
