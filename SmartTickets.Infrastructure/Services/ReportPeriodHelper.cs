using System.Globalization;

namespace SmartTickets.Infrastructure.Services;

public sealed record ResolvedReportPeriod(
    DateTime? From,
    DateTime? To,
    string TimeZone);

public static class ReportPeriodHelper
{
    public const string DefaultTimeZone = "Africa/Tunis";

    public static DateTime ResolveTunisMonthStartUtc(DateTime referenceTimeUtc)
    {
        var zone = GetTunisTimeZone();
        var referenceUtc = DateTime.SpecifyKind(referenceTimeUtc, DateTimeKind.Utc);
        var local = TimeZoneInfo.ConvertTimeFromUtc(referenceUtc, zone);
        var monthStartLocal = new DateTime(
            local.Year,
            local.Month,
            1,
            0, 0, 0,
            DateTimeKind.Unspecified);
        return DateTime.SpecifyKind(
            TimeZoneInfo.ConvertTimeToUtc(monthStartLocal, zone),
            DateTimeKind.Utc);
    }

    public static DateTime AddTunisMonthsUtc(DateTime monthStartUtc, int months)
    {
        var monthStart = ResolveTunisMonthStartUtc(monthStartUtc);
        var zone = GetTunisTimeZone();
        var local = TimeZoneInfo.ConvertTimeFromUtc(monthStart, zone);
        var shiftedLocal = local.AddMonths(months);
        return DateTime.SpecifyKind(
            TimeZoneInfo.ConvertTimeToUtc(shiftedLocal, zone),
            DateTimeKind.Utc);
    }

    public static DateOnly ResolveTunisMonth(DateTime utcValue)
    {
        var zone = GetTunisTimeZone();
        var local = TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.SpecifyKind(utcValue, DateTimeKind.Utc),
            zone);
        return new DateOnly(local.Year, local.Month, 1);
    }

    public static ResolvedReportPeriod Resolve(
        DateTime? requestedFrom,
        DateTime? requestedTo,
        string? requestedTimeZone,
        DateTime referenceTimeUtc)
    {
        var timeZoneName = string.IsNullOrWhiteSpace(requestedTimeZone)
            ? DefaultTimeZone
            : requestedTimeZone.Trim();

        if (!string.Equals(timeZoneName, DefaultTimeZone, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(timeZoneName, "UTC", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The report timezone must be UTC or Africa/Tunis.");
        }

        if (string.Equals(timeZoneName, "UTC", StringComparison.OrdinalIgnoreCase))
            timeZoneName = "UTC";
        else
            timeZoneName = DefaultTimeZone;

        var zone = GetTimeZone(timeZoneName);
        if (!requestedFrom.HasValue && !requestedTo.HasValue)
        {
            var referenceUtc = DateTime.SpecifyKind(referenceTimeUtc, DateTimeKind.Utc);
            var referenceLocal = TimeZoneInfo.ConvertTimeFromUtc(referenceUtc, zone);
            var endLocal = new DateTime(referenceLocal.Year, referenceLocal.Month, 1, 0, 0, 0, DateTimeKind.Unspecified);
            var startLocal = endLocal.AddMonths(-3);
            return new ResolvedReportPeriod(
                ConvertLocalToUtc(startLocal, zone),
                ConvertLocalToUtc(endLocal, zone),
                timeZoneName);
        }

        DateTime? from = requestedFrom.HasValue
            ? ConvertLocalDateToUtc(requestedFrom.Value, zone)
            : null;
        DateTime? to = requestedTo.HasValue
            ? ConvertLocalDateToUtc(requestedTo.Value.Date.AddDays(1), zone)
            : null;

        if (from.HasValue && to.HasValue && from.Value >= to.Value)
            throw new ArgumentException("'from' must be less than 'to'.");

        return new ResolvedReportPeriod(from, to, timeZoneName);
    }

    public static (DateTime From, DateTime To) ResolvePreviousThreeMonths(
        DateTime currentFrom,
        DateTime currentTo,
        string timeZoneName)
    {
        var zone = GetTimeZone(timeZoneName);
        var currentFromLocal = TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.SpecifyKind(currentFrom, DateTimeKind.Utc), zone);
        var currentToLocal = TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.SpecifyKind(currentTo, DateTimeKind.Utc), zone);

        if (currentFromLocal.Day != 1 || currentToLocal.Day != 1)
            return ResolvePreviousPeriod(currentFrom, currentTo, timeZoneName);

        var currentPeriodStart = new DateTime(
            currentFromLocal.Year,
            currentFromLocal.Month,
            1,
            0, 0, 0,
            DateTimeKind.Unspecified);
        var previousPeriodEnd = currentPeriodStart;
        var previousPeriodStart = previousPeriodEnd.AddMonths(-3);

        return (
            ConvertLocalToUtc(previousPeriodStart, zone),
            ConvertLocalToUtc(previousPeriodEnd, zone));
    }

    public static (DateTime From, DateTime To) ResolvePreviousPeriod(
        DateTime currentFrom,
        DateTime currentTo,
        string timeZoneName)
    {
        _ = GetTimeZone(timeZoneName);
        var currentFromUtc = DateTime.SpecifyKind(currentFrom, DateTimeKind.Utc);
        var currentToUtc = DateTime.SpecifyKind(currentTo, DateTimeKind.Utc);
        var duration = currentToUtc - currentFromUtc;
        if (duration <= TimeSpan.Zero)
            throw new ArgumentException("The current report period must have a positive duration.");

        return (currentFromUtc - duration, currentFromUtc);
    }

    public static DateTime ConvertToLocalTime(DateTime utcValue, string timeZoneName)
    {
        var zone = GetTimeZone(timeZoneName);
        return TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.SpecifyKind(utcValue, DateTimeKind.Utc),
            zone);
    }

    private static DateTime ConvertLocalDateToUtc(DateTime value, TimeZoneInfo zone)
    {
        var local = new DateTime(value.Year, value.Month, value.Day, 0, 0, 0, DateTimeKind.Unspecified);
        return ConvertLocalToUtc(local, zone);
    }

    private static DateTime ConvertLocalToUtc(DateTime local, TimeZoneInfo zone)
    {
        if (zone.Id == "UTC")
            return DateTime.SpecifyKind(local, DateTimeKind.Utc);
        return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeToUtc(local, zone), DateTimeKind.Utc);
    }

    private static TimeZoneInfo GetTimeZone(string timeZoneName)
    {
        if (timeZoneName == "UTC")
            return TimeZoneInfo.Utc;

        if (string.Equals(timeZoneName, DefaultTimeZone, StringComparison.OrdinalIgnoreCase))
            return GetTunisTimeZone();

        return TimeZoneInfo.FindSystemTimeZoneById(timeZoneName);
    }

    private static TimeZoneInfo GetTunisTimeZone()
    {
        if (!TimeZoneInfo.TryConvertIanaIdToWindowsId(DefaultTimeZone, out var windowsTimeZoneId))
        {
            throw new TimeZoneNotFoundException(
                $"The IANA time zone '{DefaultTimeZone}' has no Windows time zone mapping on this system.");
        }

        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(windowsTimeZoneId);
        }
        catch (TimeZoneNotFoundException exception)
        {
            throw new TimeZoneNotFoundException(
                $"The Windows time zone '{windowsTimeZoneId}' mapped from '{DefaultTimeZone}' could not be resolved.",
                exception);
        }
        catch (InvalidTimeZoneException exception)
        {
            throw new InvalidTimeZoneException(
                $"The Windows time zone '{windowsTimeZoneId}' mapped from '{DefaultTimeZone}' has invalid rules.",
                exception);
        }

        var expectedOffset = TimeSpan.FromHours(1);
        var currentYear = DateTime.UtcNow.Year;
        if (zone.BaseUtcOffset != expectedOffset ||
            HasDaylightSavingAdjustment(zone, currentYear) ||
            HasDaylightSavingAdjustment(zone, currentYear + 1) ||
            !HasTunisianOffset(zone, currentYear, expectedOffset) ||
            !HasTunisianOffset(zone, currentYear + 1, expectedOffset))
        {
            throw new InvalidTimeZoneException(
                $"The Windows time zone '{windowsTimeZoneId}' mapped from '{DefaultTimeZone}' does not provide UTC+01:00 without daylight-saving transitions.");
        }

        return zone;
    }

    private static bool HasDaylightSavingAdjustment(TimeZoneInfo zone, int year)
    {
        return zone.GetAdjustmentRules().Any(rule =>
            rule.DaylightDelta != TimeSpan.Zero &&
            rule.DateStart.Year <= year &&
            rule.DateEnd.Year >= year);
    }

    private static bool HasTunisianOffset(TimeZoneInfo zone, int year, TimeSpan expectedOffset)
    {
        var january = new DateTime(year, 1, 15, 12, 0, 0, DateTimeKind.Unspecified);
        var july = new DateTime(year, 7, 15, 12, 0, 0, DateTimeKind.Unspecified);

        return zone.GetUtcOffset(january) == expectedOffset &&
            zone.GetUtcOffset(july) == expectedOffset &&
            !zone.IsDaylightSavingTime(january) &&
            !zone.IsDaylightSavingTime(july);
    }
}
