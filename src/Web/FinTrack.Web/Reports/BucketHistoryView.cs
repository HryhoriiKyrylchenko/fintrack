using System.Globalization;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Buckets;
using FinTrack.Web.Formatting;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Reports;

/// <summary>One bucket of the history's choice.</summary>
/// <param name="Id">The bucket.</param>
/// <param name="Bucket">Its definition.</param>
public sealed record BucketChoice(Guid Id, BucketDto Bucket)
{
    /// <summary>The bucket as every screen names it; an archived one says so.</summary>
    public string Name(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        var name = BucketNames.Display(Bucket, localizer);
        return Bucket.Status == BucketStatus.Archived ? localizer["Reports.Bucket.Archived", name] : name;
    }
}

/// <summary>The buckets whose history can be shown: active user buckets, then <c>Unallocated</c>, then archived ones.</summary>
public sealed class BucketChoices
{
    private BucketChoices(IReadOnlyList<BucketDto> buckets)
    {
        Colours = new CategoryColours(buckets);
        All =
        [
            .. buckets
                .OrderBy(bucket => bucket.Status == BucketStatus.Archived ? 2 : bucket.SystemRole == BucketSystemRole.None ? 0 : 1)
                .Select(bucket => new BucketChoice(bucket.Id, bucket)),
        ];
    }

    /// <summary>The choices, in their order.</summary>
    public IReadOnlyList<BucketChoice> All { get; }

    /// <summary>The colours of these buckets.</summary>
    public CategoryColours Colours { get; }

    /// <summary>The choices of <paramref name="buckets"/>, all of them (archived included), in the order of <c>GetBuckets</c>.</summary>
    public static BucketChoices From(IReadOnlyList<BucketDto> buckets)
    {
        ArgumentNullException.ThrowIfNull(buckets);
        return new BucketChoices(buckets);
    }

    /// <summary>The asked bucket; without one, or for an unknown one, the first choice; <c>null</c> without any.</summary>
    public BucketChoice? Resolve(Guid? asked) => All.FirstOrDefault(choice => choice.Id == asked) ?? (All.Count > 0 ? All[0] : null);
}

/// <summary>One figure of a history point: its name and where the point has it.</summary>
/// <param name="LabelKey">The resource key of its name.</param>
/// <param name="Of">The figure of a point.</param>
public sealed record BucketColumn(string LabelKey, Func<BucketHistoryPointDto, Money> Of);

/// <summary>Figures that belong together: one table of its own on wide screens.</summary>
/// <param name="TitleKey">The resource key of its heading.</param>
/// <param name="Columns">Its figures.</param>
public sealed record BucketColumnGroup(string TitleKey, IReadOnlyList<BucketColumn> Columns);

/// <summary>
/// One bucket's history as the page shows it (plan 2 step 24). Every figure is the Api's (<see cref="BucketHistoryDto"/>): this class
/// leaves out the leading months in which every figure is zero, so chart, table and CSV start alike, and words the rest.
/// </summary>
public sealed class BucketHistoryView
{
    /// <summary>The name of the charted figure of a savings bucket.</summary>
    public const string AvailableKey = "Reports.Bucket.Available";

    /// <summary>Its name for an investment bucket, as on the overview card: net invested, which may be below zero.</summary>
    public const string InvestedKey = "Reports.Bucket.Invested";

    private readonly bool isInvestment;

    /// <summary>Every figure of a point, grouped, as a savings bucket names them (see <see cref="ColumnGroups"/>).</summary>
    public static IReadOnlyList<BucketColumnGroup> Groups { get; } =
    [
        new("Reports.Bucket.Group.Balances",
        [
            new(AvailableKey, point => point.Available),
            new("Reports.Bucket.NetContributed", point => point.NetContributed),
            new("Reports.Bucket.OutstandingPrincipal", point => point.OutstandingPrincipal),
        ]),
        new("Reports.Bucket.Group.InAndOut",
        [
            new("Reports.Monthly.Line.OpeningBalances", point => point.OpeningBalance),
            new("Reports.Monthly.Line.Income", point => point.Deposits),
            new("Reports.Monthly.Line.Spends", point => point.Spends),
            new("Reports.Monthly.Line.AdjustmentsUp", point => point.AdjustmentsUp),
            new("Reports.Monthly.Line.AdjustmentsDown", point => point.AdjustmentsDown),
        ]),
        new("Reports.Bucket.Group.Moves",
        [
            new("Reports.Monthly.Line.TransfersIn", point => point.TransfersIn),
            new("Reports.Monthly.Line.TransfersOut", point => point.TransfersOut),
            new("Reports.Bucket.LentOut", point => point.LentOut),
            new("Reports.Bucket.RepaidToBucket", point => point.RepaidToBucket),
            new("Reports.Bucket.BorrowedIn", point => point.BorrowedIn),
            new("Reports.Bucket.RepaidFromBucket", point => point.RepaidFromBucket),
        ]),
    ];

    /// <summary>The view of <paramref name="report"/>, of a bucket of <paramref name="kind"/>.</summary>
    public BucketHistoryView(BucketHistoryDto report, BucketKind kind)
    {
        ArgumentNullException.ThrowIfNull(report);
        isInvestment = kind == BucketKind.Investment;
        Report = report;
        Points = [.. report.Points.SkipWhile(point => Groups.SelectMany(group => group.Columns).All(column => column.Of(point).Amount == 0m))];
    }

    /// <summary>The Api's report.</summary>
    public BucketHistoryDto Report { get; }

    /// <summary>The resource key of the charted figure's name.</summary>
    public string BalanceKey => isInvestment ? InvestedKey : AvailableKey;

    /// <summary>The resource key of the report's title.</summary>
    public string TitleKey => isInvestment ? "Reports.Bucket.TitleInvested" : "Reports.Bucket.Title";

    /// <summary>The resource key of the hint above the rows on phones.</summary>
    public string RowsHintKey => isInvestment ? "Reports.Bucket.RowsHintInvested" : "Reports.Bucket.RowsHint";

    /// <summary><see cref="Groups"/> with the names for this bucket's kind.</summary>
    public IReadOnlyList<BucketColumnGroup> ColumnGroups =>
    [
        .. Groups.Select(group => group with
        {
            Columns = [.. group.Columns.Select(column => column.LabelKey == AvailableKey ? column with { LabelKey = BalanceKey } : column)],
        }),
    ];

    /// <summary>The months shown, oldest first.</summary>
    public IReadOnlyList<BucketHistoryPointDto> Points { get; }

    /// <summary>The current month in the owner's time zone, from the day the report was made.</summary>
    public YearMonth CurrentMonth => YearMonth.FromDate(Report.KnownOn);

    /// <summary>Whether no month is left to show.</summary>
    public bool IsEmpty => Points.Count == 0;

    /// <summary>The line's values (<c>Available</c>), for drawing only.</summary>
    public double?[] ChartValues => [.. Points.Select(point => (double?)point.Available.Amount)];

    /// <summary>The X labels.</summary>
    public string[] Labels(IStringLocalizer<SharedResource> localizer, CultureInfo culture) =>
        ChartText.MonthLabels(Points.Select(point => point.Month), CurrentMonth, localizer, culture);

    /// <summary>The tooltip of each point.</summary>
    public IReadOnlyList<string> Tooltips(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        var labels = Labels(localizer, culture);
        return [.. Points.Select((point, index) => ChartText.Tooltip(labels[index], point.Available, localizer, culture))];
    }

    /// <summary>A month as the table names it: "Today" for the current one.</summary>
    public string MonthName(BucketHistoryPointDto point, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(point);
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        return point.Month == CurrentMonth ? localizer["Reports.Chart.Today"].Value : MonthText.Format(point.Month, culture);
    }

    /// <summary>The text alternative of the chart (DESIGN 10).</summary>
    public string Description(string bucketName, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer[isInvestment ? "Reports.Bucket.DescriptionInvested" : "Reports.Bucket.Description", bucketName, MonthText.Format(Points[0].Month, culture), MonthText.Format(Points[^1].Month, culture)];
    }

    /// <summary>The accessible name of "Export CSV", starting with the visible label.</summary>
    public string ExportName(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer["Reports.ExportNamed", MonthText.Format(Points[0].Month, culture), MonthText.Format(Points[^1].Month, culture)];
    }
}
