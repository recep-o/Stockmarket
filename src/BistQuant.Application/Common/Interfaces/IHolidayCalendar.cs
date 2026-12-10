namespace BistQuant.Application.Common.Interfaces;

public interface IHolidayCalendar
{
    bool IsHoliday(DateOnly date);
    bool IsHalfDay(DateOnly date);
    MarketSessionOverride? GetOverride(DateOnly date);
    IReadOnlyCollection<DateOnly> GetHolidays();
    IReadOnlyCollection<MarketSessionOverride> GetOverrides();

    /// <summary>
    /// True when the holidays and half-days of <paramref name="year"/> are known (built in or declared
    /// via <c>BistSession:CalendarYears</c>). For other years every weekday is treated as a full session.
    /// </summary>
    bool HasCalendarForYear(int year);
}
