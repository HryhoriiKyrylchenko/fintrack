using System.Globalization;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Formatting;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Reports;

/// <summary>
/// The words and numbers every report chart shares (plan 2 step 24, C8). Chart values are for drawing only: what a reader takes from a
/// chart is text made here from the report's own amounts.
/// </summary>
public static class ChartText
{
    /// <summary>
    /// The label of each month on the X axis and in the tooltip: short month and year ("Nov 26"), and "Today" for the current
    /// month. Labels are unique, which the tooltip relies on.
    /// </summary>
    public static string[] MonthLabels(IEnumerable<YearMonth> months, YearMonth current, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(months);
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        return [.. months.Select(month => month == current ? localizer["Reports.Chart.Today"].Value : month.FirstDay.ToString("MMM yy", culture))];
    }

    /// <summary>A tooltip's text: the point's label and its amount with the currency code.</summary>
    public static string Tooltip(string label, Money amount, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer["Reports.Chart.Tooltip", label, MoneyFormatter.Format(amount, culture)];
    }

    /// <summary>
    /// The tooltip of a point of a chart. For lines and bars (<paramref name="labels"/> given) <paramref name="index"/> is the series and the
    /// point is found by its X label; for a donut (<paramref name="labels"/> <c>null</c>) <paramref name="index"/> is the slice of the only
    /// series. Empty when there is no such point.
    /// </summary>
    /// <param name="titles">The texts, one list per series, one text per point.</param>
    /// <param name="labels">The X labels, or <c>null</c> for a donut.</param>
    /// <param name="index">MudBlazor's index of the hovered path.</param>
    /// <param name="labelX">MudBlazor's X label of the hovered point.</param>
    public static string TooltipOf(IReadOnlyList<IReadOnlyList<string>> titles, IReadOnlyList<string>? labels, int index, string? labelX)
    {
        ArgumentNullException.ThrowIfNull(titles);

        var series = labels is null ? 0 : index;
        var point = labels is null ? index : labels.TakeWhile(label => label != labelX).Count();
        return series >= 0 && series < titles.Count && point >= 0 && point < titles[series].Count ? titles[series][point] : string.Empty;
    }

    /// <summary>
    /// A tick of the Y axis: grouped as the owner writes money, at most two decimals, with the real minus sign (U+2212).
    /// </summary>
    public static string Axis(double value, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);

        // Rounded first, so a tick that rounds to nothing is "0" and never a signed zero.
        var tick = Math.Round((decimal)value, 2);
        var text = (tick == 0m ? 0m : Math.Abs(tick)).ToString("#,##0.##", MoneyFormatter.NumberFormat(culture));
        return tick < 0m ? MoneyFormatter.MinusSign + text : text;
    }

    /// <summary>
    /// Every how many points the X axis names one, so the month labels do not overlap: at most 4 labels on a phone, where amounts in the
    /// millions widen the Y axis (plan 2c E27), and 12 on a wide screen.
    /// </summary>
    public static int LabelInterval(int points, bool narrow)
    {
        var labels = narrow ? 4 : 12;
        return Math.Max(1, (points + labels - 1) / labels);
    }
}

/// <summary>Captions every report shares.</summary>
public static class ReportText
{
    /// <summary>"As known on &lt;day&gt;: ..." (DESIGN 12): the report includes every correction made since.</summary>
    public static string KnownOn(DateOnly day, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer["Reports.KnownOn", MonthlyReportView.Day(day, culture)];
    }
}
