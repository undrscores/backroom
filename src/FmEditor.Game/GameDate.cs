namespace FmEditor.Game;

/// <summary>
/// The save's current date isn't located in memory, but clubs sign contracts every few days all over the world, so the
/// newest signing date is a close estimate of it.
/// </summary>
public static class GameDate
{
    /// <summary>How many of the newest dates to skip, so one corrupt record can't set the date.</summary>
    private const int Outliers = 2;

    /// <summary>Converts a 1-based day of year, returning null when the date is invalid.</summary>
    public static DateOnly? FromDayOfYear(int year, int day)
    {
        if (year is < 1 or > 9999 || day < 1 || day > (DateTime.IsLeapYear(year) ? 366 : 365)) return null;
        return new DateOnly(year, 1, 1).AddDays(day - 1);
    }

    public static DateOnly? Estimate(IEnumerable<DateOnly?> signedDates)
    {
        var newest = signedDates.OfType<DateOnly>().OrderByDescending(d => d).Take(Outliers + 1).ToList();
        return newest.Count == 0 ? null : newest[^1];
    }
}
