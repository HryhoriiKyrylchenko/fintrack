using System.Globalization;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Formatting;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Reports;

/// <summary>One series of plan versus actual: a currency's total (no bucket) or one bucket.</summary>
/// <param name="BucketId">The bucket, or <c>null</c> for the total of <paramref name="Currency"/>.</param>
/// <param name="Currency">The currency of the series' amounts.</param>
public sealed record PlanSeriesChoice(Guid? BucketId, Currency Currency);

/// <summary>One month of the plan versus actual table.</summary>
/// <param name="Month">The month, or "Today" for the current one.</param>
/// <param name="Planned">What the plans accrued.</param>
/// <param name="Contributed">What was contributed to them.</param>
public sealed record PlanMonthRow(string Month, Money Planned, Money Contributed);

/// <summary>
/// Plan versus actual as the page shows it (plan 2 step 24). Every figure is the Api's (<see cref="PlanVersusActualDto"/>): this class
/// adds nothing up; it offers the Api's series, one at a time, and words them.
/// </summary>
public sealed class PlanVersusActualView
{
    /// <summary>The most months a phone draws; a longer period shows the table there.</summary>
    public const int PhoneMonths = 12;

    /// <summary>The view of <paramref name="report"/>.</summary>
    public PlanVersusActualView(PlanVersusActualDto report)
    {
        ArgumentNullException.ThrowIfNull(report);
        Report = report;
        Choices =
        [
            .. report.Currencies.Select(total => new PlanSeriesChoice(null, total.Currency)),
            .. report.Buckets.Select(bucket => new PlanSeriesChoice(bucket.BucketId, bucket.Currency)),
        ];
    }

    /// <summary>The Api's report.</summary>
    public PlanVersusActualDto Report { get; }

    /// <summary>The series offered: each currency's total, then each bucket.</summary>
    public IReadOnlyList<PlanSeriesChoice> Choices { get; }

    /// <summary>Whether no plan has anything in the period.</summary>
    public bool IsEmpty => Choices.Count == 0;

    /// <summary>The current month in the owner's time zone, from the day the report was made.</summary>
    public YearMonth CurrentMonth => YearMonth.FromDate(Report.KnownOn);

    /// <summary>Whether the period has more months than a phone draws.</summary>
    public bool IsTooLongForPhone => !IsEmpty && Points(Choices[0]).Count > PhoneMonths;

    /// <summary><paramref name="wanted"/> when the report still has it, else the first currency's total.</summary>
    /// <exception cref="InvalidOperationException">The report has no series.</exception>
    public PlanSeriesChoice Resolve(PlanSeriesChoice? wanted) => wanted is not null && Choices.Contains(wanted) ? wanted : Choices.First();

    /// <summary>The months of a series of <see cref="Choices"/>, oldest first.</summary>
    public IReadOnlyList<PlanVersusActualPointDto> Points(PlanSeriesChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        return choice.BucketId is { } bucketId
            ? Report.Buckets.First(bucket => bucket.BucketId == bucketId).Points
            : Report.Currencies.First(total => total.Currency == choice.Currency).Points;
    }

    /// <summary>A series' name in the choice.</summary>
    public string ChoiceName(PlanSeriesChoice choice, IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(localizer);
        return choice.BucketId is { } bucketId
            ? localizer["Reports.Plans.Series.Bucket", Report.Buckets.First(bucket => bucket.BucketId == bucketId).BucketName, choice.Currency.Code]
            : localizer["Reports.Plans.Series.Total", choice.Currency.Code];
    }

    /// <summary>The X labels.</summary>
    public string[] Labels(PlanSeriesChoice choice, IStringLocalizer<SharedResource> localizer, CultureInfo culture) =>
        ChartText.MonthLabels(Points(choice).Select(point => point.Month), CurrentMonth, localizer, culture);

    /// <summary>The planned bars, for drawing only.</summary>
    public double?[] PlannedValues(PlanSeriesChoice choice) => [.. Points(choice).Select(point => (double?)point.Accrued.Amount)];

    /// <summary>The contributed bars, for drawing only.</summary>
    public double?[] ContributedValues(PlanSeriesChoice choice) => [.. Points(choice).Select(point => (double?)point.Contributed.Amount)];

    /// <summary>The tooltips of the two series: planned first.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Tooltips(PlanSeriesChoice choice, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        var labels = Labels(choice, localizer, culture);
        var points = Points(choice);
        IReadOnlyList<string> Of(string nameKey, Func<PlanVersusActualPointDto, Money> amount) =>
            [.. points.Select((point, index) => localizer["Reports.Chart.SeriesTooltip", labels[index], localizer[nameKey].Value, MoneyFormatter.Format(amount(point), culture)].Value)];

        return [Of("Reports.Plans.Planned", point => point.Accrued), Of("Reports.Plans.Contributed", point => point.Contributed)];
    }

    /// <summary>The rows of the table, oldest first.</summary>
    public IReadOnlyList<PlanMonthRow> Rows(PlanSeriesChoice choice, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        return
        [
            .. Points(choice).Select(point => new PlanMonthRow(
                point.Month == CurrentMonth ? localizer["Reports.Chart.Today"].Value : MonthText.Format(point.Month, culture),
                point.Accrued,
                point.Contributed)),
        ];
    }

    /// <summary>The text alternative of the chart (DESIGN 10).</summary>
    public string Description(PlanSeriesChoice choice, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        var points = Points(choice);
        return localizer["Reports.Plans.Description", ChoiceName(choice, localizer), MonthText.Format(points[0].Month, culture), MonthText.Format(points[^1].Month, culture)];
    }

    /// <summary>The accessible name of "Export CSV", starting with the visible label.</summary>
    public string ExportName(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer["Reports.ExportNamed", MonthText.Format(Report.From, culture), MonthText.Format(Report.To, culture)];
    }
}
