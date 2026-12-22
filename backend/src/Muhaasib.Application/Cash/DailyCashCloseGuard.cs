using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Application.Cash;

/// <summary>
/// API-enforced guard blocking further financial postings for a shop branch/date
/// once its daily cash session is <see cref="DailyCashSessionStatus.Closed"/>,
/// until an Owner explicitly reopens it with a reason (requirements §12.3).
/// </summary>
public static class DailyCashCloseGuard
{
    public static async Task EnsureDayOpenAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid branchId,
        DateOnly businessDate,
        CancellationToken ct)
    {
        if (branchId == Guid.Empty || businessDate == default)
            return;

        // Check in-transaction tracked state first in case a session was closed earlier in the same unit of work.
        var tracked = db.ChangeTracker.Entries<DailyCashSession>()
            .FirstOrDefault(e => e.Entity.TenantId == tenantId
                && e.Entity.BranchId == branchId
                && e.Entity.BusinessDate == businessDate);
        if (tracked is not null)
        {
            if (string.Equals(tracked.Entity.Status, DailyCashSessionStatus.Closed, StringComparison.Ordinal))
            {
                throw new DomainValidationException(
                    "cash_day_closed",
                    $"Shop day {businessDate:yyyy-MM-dd} is closed. An owner must reopen it before posting further transactions.");
            }
            return;
        }

        var isClosed = await db.Set<DailyCashSession>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(s => s.TenantId == tenantId
                && s.BranchId == branchId
                && s.BusinessDate == businessDate
                && s.Status == DailyCashSessionStatus.Closed, ct);

        if (isClosed)
        {
            throw new DomainValidationException(
                "cash_day_closed",
                $"Shop day {businessDate:yyyy-MM-dd} is closed. An owner must reopen it before posting further transactions.");
        }
    }
}
