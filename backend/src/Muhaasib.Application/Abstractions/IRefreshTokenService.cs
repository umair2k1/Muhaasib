using Muhaasib.Domain.Identity;

namespace Muhaasib.Application.Abstractions;

public interface IRefreshTokenService
{
    Task<(string rawToken, RefreshToken record)> IssueAsync(Guid tenantId, Guid userId, Guid familyId, CancellationToken ct, string? deviceId = null);
}
