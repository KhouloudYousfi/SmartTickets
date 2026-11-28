using SmartTickets.Infrastructure.Services;
using Xunit.Abstractions;

namespace SmartTickets.Tests.Report;

public sealed class ReportPeriodTimeZoneTests
{
    private readonly ITestOutputHelper _output;

    public ReportPeriodTimeZoneTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void DirectIanaResolutionIfAvailableHasTunisianRules()
    {
        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById("Africa/Tunis");
        }
        catch (TimeZoneNotFoundException)
        {
            _output.WriteLine("Africa/Tunis is not directly resolvable; the verified Windows mapping is used.");
            return;
        }

        _output.WriteLine($"Africa/Tunis resolves directly as '{zone.Id}'.");
        foreach (var year in new[] { 2026, 2027 })
        {
            var january = new DateTime(year, 1, 15, 12, 0, 0, DateTimeKind.Unspecified);
            var july = new DateTime(year, 7, 15, 12, 0, 0, DateTimeKind.Unspecified);

            Assert.Equal(TimeSpan.FromHours(1), zone.GetUtcOffset(january));
            Assert.Equal(TimeSpan.FromHours(1), zone.GetUtcOffset(july));
            Assert.False(zone.IsDaylightSavingTime(january));
            Assert.False(zone.IsDaylightSavingTime(july));
            Assert.DoesNotContain(
                zone.GetAdjustmentRules(),
                rule => rule.DaylightDelta != TimeSpan.Zero &&
                    rule.DateStart.Year <= year &&
                    rule.DateEnd.Year >= year);
        }
    }

    [Fact]
    public void AfricaTunisMapsToWindowsZoneWithTunisianCurrentRules()
    {
        Assert.True(TimeZoneInfo.TryConvertIanaIdToWindowsId("Africa/Tunis", out var windowsTimeZoneId));
        Assert.Equal("W. Central Africa Standard Time", windowsTimeZoneId);

        var zone = TimeZoneInfo.FindSystemTimeZoneById(windowsTimeZoneId);
        var expectedOffset = TimeSpan.FromHours(1);

        Assert.Equal(expectedOffset, zone.BaseUtcOffset);
        foreach (var year in new[] { 2026, 2027 })
        {
            var january = new DateTime(year, 1, 15, 12, 0, 0, DateTimeKind.Unspecified);
            var july = new DateTime(year, 7, 15, 12, 0, 0, DateTimeKind.Unspecified);

            Assert.Equal(expectedOffset, zone.GetUtcOffset(january));
            Assert.Equal(expectedOffset, zone.GetUtcOffset(july));
            Assert.False(zone.IsDaylightSavingTime(january));
            Assert.False(zone.IsDaylightSavingTime(july));
            Assert.DoesNotContain(
                zone.GetAdjustmentRules(),
                rule => rule.DaylightDelta != TimeSpan.Zero &&
                    rule.DateStart.Year <= year &&
                    rule.DateEnd.Year >= year);
        }
    }

    [Fact]
    public void ConvertToLocalTimeUsesTunisianOffsetAroundMidnight()
    {
        var beforeMidnightUtc = new DateTime(2026, 1, 31, 22, 59, 59, DateTimeKind.Utc);
        var midnightUtc = new DateTime(2026, 1, 31, 23, 0, 0, DateTimeKind.Utc);
        var julyUtc = new DateTime(2026, 7, 15, 12, 0, 0, DateTimeKind.Utc);

        var beforeMidnightLocal = ReportPeriodHelper.ConvertToLocalTime(beforeMidnightUtc, "Africa/Tunis");
        var midnightLocal = ReportPeriodHelper.ConvertToLocalTime(midnightUtc, "Africa/Tunis");
        var julyLocal = ReportPeriodHelper.ConvertToLocalTime(julyUtc, "Africa/Tunis");

        Assert.Equal(new DateTime(2026, 1, 31, 23, 59, 59), beforeMidnightLocal);
        Assert.Equal(DateTimeKind.Unspecified, beforeMidnightLocal.Kind);
        Assert.Equal(new DateTime(2026, 2, 1, 0, 0, 0), midnightLocal);
        Assert.Equal(new DateTime(2026, 7, 15, 13, 0, 0), julyLocal);
    }

    [Fact]
    public void ResolveConvertsTunisianCivilDateWithoutShiftingItsMonth()
    {
        var period = ReportPeriodHelper.Resolve(
            new DateTime(2026, 2, 1),
            null,
            "Africa/Tunis",
            new DateTime(2026, 2, 15, 12, 0, 0, DateTimeKind.Utc));

        Assert.Equal(new DateTime(2026, 1, 31, 23, 0, 0, DateTimeKind.Utc), period.From);
    }

    [Fact]
    public void ConvertToLocalTimeThrowsWhenRequestedTimeZoneCannotBeResolved()
    {
        var exception = Assert.Throws<TimeZoneNotFoundException>(() =>
            ReportPeriodHelper.ConvertToLocalTime(
                new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                "Africa/Not-A-Real-Time-Zone"));

        Assert.Contains("Africa/Not-A-Real-Time-Zone", exception.Message);
    }
}
