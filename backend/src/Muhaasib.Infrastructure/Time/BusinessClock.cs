using Muhaasib.Application.Abstractions;

namespace Muhaasib.Infrastructure.Time;

/// <summary>
/// Authoritative business clock backed by <see cref="TimeProvider"/> and pinned to Indian Standard Time (Asia/Kolkata).
/// </summary>
public sealed class BusinessClock : IBusinessClock
{
    private readonly TimeProvider _timeProvider;

    public BusinessClock(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        BusinessTimeZone = IstTimeZone;
    }

    public static TimeZoneInfo IstTimeZone { get; } = ResolveIstTimeZone();

    public TimeZoneInfo BusinessTimeZone { get; }

    public DateTimeOffset UtcNow => _timeProvider.GetUtcNow();

    public DateTimeOffset LocalNow => TimeZoneInfo.ConvertTime(UtcNow, BusinessTimeZone);

    public DateOnly BusinessDate => DateOnly.FromDateTime(LocalNow.DateTime);

    public (DateTimeOffset StartUtc, DateTimeOffset EndUtc) GetUtcDayWindow(DateOnly businessDate)
    {
        var startLocal = businessDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var startUtc = new DateTimeOffset(startLocal, BusinessTimeZone.GetUtcOffset(startLocal)).ToUniversalTime();

        var endLocal = businessDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var endUtc = new DateTimeOffset(endLocal, BusinessTimeZone.GetUtcOffset(endLocal)).ToUniversalTime();

        return (startUtc, endUtc);
    }

    private static TimeZoneInfo ResolveIstTimeZone()
    {
        foreach (var id in new[] { "Asia/Kolkata", "India Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
        }

        return TimeZoneInfo.CreateCustomTimeZone(
            "IST",
            TimeSpan.FromHours(5.5),
            "India Standard Time",
            "IST");
    }
}
