using System.Globalization;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Web.Formatting;

/// <summary>
/// Months as the owner sees them (DESIGN 6): the culture's year-month pattern, in the app's language ("November 2026"; <c>OwnerCulture</c>).
/// Every screen and the error texts format a month here, so one month reads the same everywhere. Also the conversion to and from the
/// month picker, which works on whole dates.
/// </summary>
public static class MonthText
{
    /// <summary>The month in <paramref name="culture"/>'s year-month pattern.</summary>
    public static string Format(YearMonth month, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return month.FirstDay.ToString("Y", culture);
    }

    /// <summary>The picker's date for <paramref name="month"/>: its first day; <c>null</c> for no month.</summary>
    public static DateTime? ToPickerDate(YearMonth? month) =>
        month is { } value ? value.FirstDay.ToDateTime(TimeOnly.MinValue) : null;

    /// <summary>The month of the picker's date, whatever its day; <c>null</c> when nothing is picked.</summary>
    public static YearMonth? FromPickerDate(DateTime? date) =>
        date is { } value ? new YearMonth(value.Year, value.Month) : null;
}
