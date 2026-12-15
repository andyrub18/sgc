using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Sgc.Shared.Infrastructure.Time;

namespace Sgc.Shared.Tests.Time;

/// <summary>
/// Time zones by their IANA names (Phase 1 task B8): a request that sends days names the browser's zone, and each day starts at midnight there,
/// at that day's own offset. The Host refuses to start without the zones' data.
/// </summary>
public sealed class TimeZonesTests
{
    // A zone whose clocks jump from 00:00 to 01:00 on 8 March, and go back from 01:00 to 00:00 on 1 November: midnight is skipped, then repeated.
    private static readonly TimeZoneInfo _midnightChanges = TimeZoneInfo.CreateCustomTimeZone(
        "Test/MidnightChanges",
        TimeSpan.FromHours(-5),
        "Midnight changes",
        "Standard",
        "Daylight",
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                DateTime.MinValue.Date,
                DateTime.MaxValue.Date,
                TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 0, 0, DateTimeKind.Unspecified), 3, 8),
                TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 1, 0, 0, DateTimeKind.Unspecified), 11, 1)),
        ]);

    [Theory]
    [InlineData("America/Port-au-Prince")]
    [InlineData("America/Martinique")]
    [InlineData("Europe/Paris")]
    [InlineData("America/Argentina/Buenos_Aires")]
    [InlineData("Etc/GMT+5")]
    [InlineData("UTC")]
    public void TryFind_KnowsAnIanaName(string name)
    {
        Assert.True(TimeZones.TryFind(name, out var zone));
        Assert.NotNull(zone);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Mars/Olympus_Mons")]
    [InlineData("../../../etc/passwd")]
    [InlineData("/usr/share/zoneinfo/America/Port-au-Prince")]
    [InlineData("America/Port-au-Prince\n")]
    [InlineData("America\\Port-au-Prince")]
    [InlineData("America/Port au Prince")]
    public void TryFind_RefusesAnyOtherName_BeforeTheFileSystem(string? name)
    {
        Assert.False(TimeZones.TryFind(name, out var zone));
        Assert.Null(zone);
    }

    [Fact]
    public void TryFind_RefusesANameLongerThanTheLimit()
    {
        Assert.False(TimeZones.TryFind(new string('A', TimeZones.NameMaxLength + 1), out _));
    }

    [Theory]
    [InlineData("2027-01-04", "2027-01-04T05:00:00Z")]
    [InlineData("2026-07-01", "2026-07-01T04:00:00Z")]
    public void StartOfDay_IsMidnightInTheZone_AtThatDaysOwnOffset(string day, string expected)
    {
        Assert.True(TimeZones.TryFind("America/Port-au-Prince", out var haiti));

        var start = TimeZones.StartOfDay(DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture), haiti);

        Assert.Equal(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), start);
        Assert.Equal(TimeSpan.Zero, start.Offset);
    }

    [Fact]
    public void StartOfDay_OfADayWhoseMidnightIsSkipped_IsWhenTheClocksJump()
    {
        var start = TimeZones.StartOfDay(new DateOnly(2026, 3, 8), _midnightChanges);

        // Midnight at the old offset: the clocks then read 01:00.
        Assert.Equal(new DateTimeOffset(2026, 3, 8, 5, 0, 0, TimeSpan.Zero), start);
        Assert.Equal(new DateTime(2026, 3, 8, 1, 0, 0, DateTimeKind.Unspecified), TimeZoneInfo.ConvertTime(start, _midnightChanges).DateTime);
    }

    [Fact]
    public void StartOfDay_OfADayWhoseMidnightIsRepeated_IsTheFirstMidnight()
    {
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 4, 0, 0, TimeSpan.Zero), TimeZones.StartOfDay(new DateOnly(2026, 11, 1), _midnightChanges));
    }

    [Fact]
    public void StartOfDay_OfOrdinaryDays_IsTheirMidnight()
    {
        Assert.Equal(new DateTimeOffset(2026, 3, 9, 4, 0, 0, TimeSpan.Zero), TimeZones.StartOfDay(new DateOnly(2026, 3, 9), _midnightChanges));
        Assert.Equal(new DateTimeOffset(2026, 11, 2, 5, 0, 0, TimeSpan.Zero), TimeZones.StartOfDay(new DateOnly(2026, 11, 2), _midnightChanges));
    }

    [Fact]
    public void StartOfDay_OfTheFirstOrLastDay_IsABug()
    {
        Assert.True(TimeZones.TryFind("Asia/Karachi", out var karachi));

        Assert.Throws<ArgumentOutOfRangeException>(() => TimeZones.StartOfDay(DateOnly.MinValue, karachi));
        Assert.Throws<ArgumentOutOfRangeException>(() => TimeZones.StartOfDay(DateOnly.MaxValue, karachi));
    }

    [Fact]
    public async Task TheDataCheck_PassesWithTheData_AndStopsTheHostWithout()
    {
        await new TimeZoneDataCheck("America/Port-au-Prince").StartingAsync(TestContext.Current.CancellationToken);

        var missing = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new TimeZoneDataCheck("Mars/Olympus_Mons").StartingAsync(TestContext.Current.CancellationToken));
        Assert.Contains("no time zone data", missing.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddTimeZoneDataCheck_RegistersOneCheck_HoweverOftenItsCalled()
    {
        var services = new ServiceCollection().AddTimeZoneDataCheck().AddTimeZoneDataCheck();

        using var provider = services.BuildServiceProvider();
        Assert.IsType<TimeZoneDataCheck>(Assert.Single(provider.GetServices<IHostedService>()));
    }
}
