using BistQuant.Application.Common.Interfaces;

namespace BistQuant.Application.Services.MarketData;

/// <summary>
/// Finds the years whose BIST holiday calendar is missing while the system depends on it: the current
/// Istanbul year, and the next year once it is less than <see cref="NextYearWarningWindow"/> away.
/// Without a calendar, holidays are treated as trading days (missing bulletins look like data gaps)
/// and half-day sessions are scheduled with a full-day close.
/// </summary>
public static class HolidayCalendarCoverage
{
    public static readonly TimeSpan NextYearWarningWindow = TimeSpan.FromDays(30);

    private static readonly TimeZoneInfo IstanbulTimeZone = ResolveIstanbulTimeZone();

    public static IReadOnlyList<int> GetMissingYears(IHolidayCalendar calendar, DateTime utcNow)
    {
        var istanbulNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), IstanbulTimeZone);
        var missing = new List<int>();

        if (!calendar.HasCalendarForYear(istanbulNow.Year))
        {
            missing.Add(istanbulNow.Year);
        }

        var nextYearStart = new DateTime(istanbulNow.Year + 1, 1, 1);
        if (nextYearStart - istanbulNow <= NextYearWarningWindow && !calendar.HasCalendarForYear(istanbulNow.Year + 1))
        {
            missing.Add(istanbulNow.Year + 1);
        }

        return missing;
    }

    public static string Describe(IReadOnlyList<int> missingYears) =>
        $"BIST holiday calendar missing for {string.Join(", ", missingYears)}. " +
        "Add the official holidays and half-days under BistSession:Holidays / BistSession:Overrides and list the year in BistSession:CalendarYears.";

    private static TimeZoneInfo ResolveIstanbulTimeZone()
    {
        foreach (var id in new[] { "Europe/Istanbul", "Turkey Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        // Türkiye has used a fixed UTC+3 offset since 2016.
        return TimeZoneInfo.CreateCustomTimeZone("Istanbul+3", TimeSpan.FromHours(3), "Istanbul", "Istanbul");
    }
}
