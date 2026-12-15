using System.Security.Cryptography;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Identity;
using Muhaasib.Domain.Identity;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.Infrastructure.Identity;

public class RefreshTokenService : IRefreshTokenService
{
    private readonly MuhaasibDbContext _db;
    private readonly IBusinessClock _clock;
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    public RefreshTokenService(MuhaasibDbContext db, IBusinessClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<(string rawToken, RefreshToken record)> IssueAsync(
        Guid tenantId, Guid userId, Guid familyId, CancellationToken ct, string? deviceId = null)
    {
        var rawToken = RefreshTokenFormat.Compose(tenantId, RandomNumberGenerator.GetBytes(32));
        var hash = RefreshTokenFormat.Hash(rawToken);
        var now = _clock.UtcNow;
        var record = RefreshToken.IssueNew(userId, hash, familyId, now.Add(Lifetime), now, deviceId);
        await _db.Set<RefreshToken>().AddAsync(record, ct);
        return (rawToken, record);
    }
}
