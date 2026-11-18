using System.Globalization;

namespace BrewTrack.Api.Common;

/// <summary>
/// The single ISO-week helper (Data Model, section 1). Weeks start on Monday and are numbered per ISO 8601.
/// Week values in the database are plain dates that must be Mondays; the ISO year and week are derived here, never stored.
/// </summary>
public static class IsoWeek
{
    public static bool IsMonday(DateOnly date) => date.DayOfWeek == DayOfWeek.Monday;

    public static DateOnly MondayOf(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    public static (int Year, int Week) Of(DateOnly date)
    {
        var dt = date.ToDateTime(TimeOnly.MinValue);
        return (ISOWeek.GetYear(dt), ISOWeek.GetWeekOfYear(dt));
    }

    /// <summary>For example 2026-W53. Note that 2027-01-01 is still in 2026-W53.</summary>
    public static string Label(DateOnly date)
    {
        var (year, week) = Of(date);
        return $"{year}-W{week:00}";
    }

    public static DateOnly AddWeeks(DateOnly date, int weeks) => date.AddDays(7 * weeks);

    public static int WeeksInYear(int isoYear) => ISOWeek.GetWeeksInYear(isoYear);

    public static DateOnly MondayOfIsoWeek(int isoYear, int isoWeek) =>
        DateOnly.FromDateTime(ISOWeek.ToDateTime(isoYear, isoWeek, DayOfWeek.Monday));
}
