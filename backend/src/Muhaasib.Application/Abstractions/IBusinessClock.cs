namespace Muhaasib.Application.Abstractions;

/// <summary>
/// Clock abstraction backed by <see cref="TimeProvider"/> aligned to the business timezone (Asia/Kolkata).
/// </summary>
public interface IBusinessClock
{
    /// <summary>Current UTC instant.</summary>
    DateTimeOffset UtcNow { get; }

    /// <summary>Current instant converted to <see cref="BusinessTimeZone"/> (IST).</summary>
    DateTimeOffset LocalNow { get; }

    /// <summary>Current calendar date in <see cref="BusinessTimeZone"/> (IST).</summary>
    DateOnly BusinessDate { get; }

    /// <summary>Authoritative business timezone (Asia/Kolkata).</summary>
    TimeZoneInfo BusinessTimeZone { get; }

    /// <summary>Returns the half-open UTC interval [StartUtc, EndUtc) for a business calendar date in IST.</summary>
    (DateTimeOffset StartUtc, DateTimeOffset EndUtc) GetUtcDayWindow(DateOnly businessDate);
}
