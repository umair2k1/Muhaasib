using FluentAssertions;
using Muhaasib.Infrastructure.Time;

namespace Muhaasib.IntegrationTests.Platform;

public class BusinessClockTests
{
    private sealed class StubTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    [Fact]
    public void BusinessDate_MapsUtcMidnightCrossingToNextIstCalendarDate()
    {
        // 2026-10-10 18:45:00Z == 2026-10-11 00:15:00 IST
        var clock = new BusinessClock(new StubTimeProvider(new DateTimeOffset(2026, 10, 10, 18, 45, 0, TimeSpan.Zero)));

        clock.BusinessDate.Should().Be(new DateOnly(2026, 10, 11));
        clock.LocalNow.Offset.Should().Be(TimeSpan.FromHours(5.5));
    }

    [Fact]
    public void GetUtcDayWindow_ReturnsExactIstHalfOpenUtcBounds()
    {
        var clock = new BusinessClock(new StubTimeProvider(DateTimeOffset.Parse("2026-10-11T10:00:00Z")));

        var (startUtc, endUtc) = clock.GetUtcDayWindow(new DateOnly(2026, 10, 11));

        startUtc.Should().Be(new DateTimeOffset(2026, 10, 10, 18, 30, 0, TimeSpan.Zero));
        endUtc.Should().Be(new DateTimeOffset(2026, 10, 11, 18, 30, 0, TimeSpan.Zero));
    }
}
