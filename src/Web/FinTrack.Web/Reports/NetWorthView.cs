using System.Globalization;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Formatting;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Reports;

/// <summary>
/// The net worth report as the page shows it (plan 2 step 24). Every figure is the Api's (<see cref="NetWorthHistoryDto"/>): this class
/// adds and converts nothing; it leaves out the months before the first entry, so the chart, the table and the CSV start alike, and words
/// the rest. A month without a converted total is a gap, never zero.
/// </summary>
public sealed class NetWorthView
{
    /// <summary>The view of <paramref name="report"/>.</summary>
    public NetWorthView(NetWorthHistoryDto report)
    {
        ArgumentNullException.ThrowIfNull(report);
        Report = report;
        Points = report.FirstEntryMonth is { } first ? [.. report.Points.Where(point => point.Month >= first)] : [];
    }

    /// <summary>The Api's report.</summary>
    public NetWorthHistoryDto Report { get; }

    /// <summary>The months shown, oldest first.</summary>
    public IReadOnlyList<NetWorthPointDto> Points { get; }

    /// <summary>The current month in the owner's time zone, from the day the report was made.</summary>
    public YearMonth CurrentMonth => YearMonth.FromDate(Report.KnownOn);

    /// <summary>Whether no month is left to show: there is no entry yet.</summary>
    public bool IsEmpty => Points.Count == 0;

    /// <summary>The line's values, for drawing only; <c>null</c> (a gap) where the Api gives no total.</summary>
    public double?[] ChartValues => [.. Points.Select(point => (double?)point.Reporting.Amount?.Amount)];

    /// <summary>Whether there is anything to draw: at least one month has a total.</summary>
    public bool HasChartValues => Points.Any(point => point.Reporting.Amount is not null);

    /// <summary>Whether some month shown has no total.</summary>
    public bool HasGap => Points.Any(point => point.Reporting.Amount is null);

    /// <summary>Whether the current month has no total (the Overview may still show one).</summary>
    public bool HasCurrentGap => Points.Any(point => point.Month == CurrentMonth && point.Reporting.Amount is null);

    /// <summary>The X labels of the chart.</summary>
    public string[] Labels(IStringLocalizer<SharedResource> localizer, CultureInfo culture) =>
        ChartText.MonthLabels(Points.Select(point => point.Month), CurrentMonth, localizer, culture);

    /// <summary>The tooltip of each point; empty for a gap, which has none.</summary>
    public IReadOnlyList<string> Tooltips(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        var labels = Labels(localizer, culture);
        return [.. Points.Select((point, index) => point.Reporting.Amount is { } amount ? ChartText.Tooltip(labels[index], amount, localizer, culture) : string.Empty)];
    }

    /// <summary>The rows of the table, oldest first.</summary>
    public IReadOnlyList<NetWorthRow> Rows(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);

        return
        [
            .. Points.Select(point => new NetWorthRow(
                point.Month == CurrentMonth ? localizer["Reports.Chart.Today"].Value : MonthText.Format(point.Month, culture),
                point.Reporting.Amount,
                Note(point, localizer, culture),
                [.. point.Currencies.Select(currency => currency.Amount)])),
        ];
    }

    /// <summary>The text alternative of the chart (DESIGN 10).</summary>
    public string Description(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer["Reports.NetWorth.Description", Report.ReportingCurrency.Code, First(culture), Last(culture)];
    }

    /// <summary>The accessible name of "Export CSV", starting with the visible label.</summary>
    public string ExportName(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer["Reports.ExportNamed", First(culture), Last(culture)];
    }

    private string First(CultureInfo culture) => MonthText.Format(Points[0].Month, culture);

    private string Last(CultureInfo culture) => MonthText.Format(Points[^1].Month, culture);

    // The rate date of the total, or why nothing was converted, or why there is no total.
    private static string Note(NetWorthPointDto point, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        var total = point.Reporting;
        if (total.Amount is not null)
        {
            return total.RateDate is { } rateDate
                ? localizer["Reports.Monthly.RatesOf", MonthlyReportView.Day(rateDate, culture)]
                : localizer["Reports.Monthly.NoConversion"];
        }

        var reason = total.UnavailableReason ?? MonthlyReportView.RateUnavailable;
        return reason == MonthlyReportView.RateUnavailable
            ? localizer["Reports.NetWorth.Note.RateUnavailable", MonthlyReportView.Day(point.Day, culture)]
            : SharedResource.ErrorText(localizer, reason);
    }
}

/// <summary>One month of the net worth table.</summary>
/// <param name="Month">The month, or "Today" for the current one.</param>
/// <param name="Total">The converted total, or <c>null</c> without one.</param>
/// <param name="Note">The rate date, that nothing was converted, or why there is no total.</param>
/// <param name="Own">Each currency's own amount, in the order of the report's currencies.</param>
public sealed record NetWorthRow(string Month, Money? Total, string Note, IReadOnlyList<Money> Own);
