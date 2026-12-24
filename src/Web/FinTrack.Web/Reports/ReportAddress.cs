using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Web.Reports;

/// <summary>The tabs of the Reports screen (plan 2 step 24), in their order on screen.</summary>
public enum ReportTab
{
    /// <summary>The monthly report.</summary>
    Monthly,

    /// <summary>Net worth over time.</summary>
    NetWorth,

    /// <summary>Plan versus actual.</summary>
    Plans,

    /// <summary>Allocation between buckets.</summary>
    Allocation,

    /// <summary>One bucket's history.</summary>
    Bucket,
}

/// <summary>
/// How far back a report over time goes (plan 2 step 24): the months end at the current month, which is one of them.
/// </summary>
/// <param name="Months">How many months, the current one included.</param>
/// <param name="AddressValue">Its value in <c>?period=</c>.</param>
/// <param name="LabelKey">The resource key of its name.</param>
public sealed record ReportPeriod(int Months, string AddressValue, string LabelKey)
{
    /// <summary>Six months.</summary>
    public static ReportPeriod SixMonths { get; } = new(6, "6m", "Reports.Period.6m");

    /// <summary>One year, the default.</summary>
    public static ReportPeriod OneYear { get; } = new(12, "1y", "Reports.Period.1y");

    /// <summary>Two years.</summary>
    public static ReportPeriod TwoYears { get; } = new(24, "2y", "Reports.Period.2y");

    /// <summary>Five years.</summary>
    public static ReportPeriod FiveYears { get; } = new(60, "5y", "Reports.Period.5y");

    /// <summary>The periods offered, shortest first.</summary>
    public static IReadOnlyList<ReportPeriod> All { get; } = [SixMonths, OneYear, TwoYears, FiveYears];

    /// <summary>The period of <c>?period=</c>; one year when absent or unreadable.</summary>
    public static ReportPeriod FromAddress(string? text) =>
        All.FirstOrDefault(period => string.Equals(period.AddressValue, text, StringComparison.OrdinalIgnoreCase)) ?? OneYear;

    /// <summary>The first and last month of the period, both included, ending at the month of <paramref name="today"/>.</summary>
    public (YearMonth From, YearMonth To) Range(DateOnly today)
    {
        var to = YearMonth.FromDate(today);
        return (to.AddMonths(1 - Months), to);
    }
}

/// <summary>The tab and the choices of the Reports screen as its address gives them (<c>?tab=</c>, <c>?period=</c>, <c>?bucket=</c>).</summary>
/// <param name="Tab">The tab to show.</param>
/// <param name="Period">The period of a report over time.</param>
/// <param name="Bucket">The bucket of the bucket history; <c>null</c> when absent, unreadable or on another tab.</param>
public sealed record ReportAddress(ReportTab Tab, ReportPeriod Period, Guid? Bucket = null)
{
    /// <summary>The screen's tabs in their order; a tab's position here is its position on screen.</summary>
    public static IReadOnlyList<ReportTab> ShownTabs { get; } =
        [ReportTab.Monthly, ReportTab.NetWorth, ReportTab.Plans, ReportTab.Allocation, ReportTab.Bucket];

    /// <summary>The value of a tab in <c>?tab=</c>; <c>null</c> for the monthly report, which the address does not name.</summary>
    public static string? TabValue(ReportTab tab) => tab switch
    {
        ReportTab.Monthly => null,
        ReportTab.NetWorth => "net-worth",
        ReportTab.Plans => "plans",
        ReportTab.Allocation => "allocation",
        ReportTab.Bucket => "bucket",
        _ => throw new ArgumentOutOfRangeException(nameof(tab), tab, "Unknown report tab."),
    };

    /// <summary>The tab a <c>?tab=</c> value names; the monthly report when absent or unreadable.</summary>
    public static ReportTab ParseTab(string? text) =>
        text is null
            ? ReportTab.Monthly
            : Enum.GetValues<ReportTab>().FirstOrDefault(tab => string.Equals(TabValue(tab), text, StringComparison.OrdinalIgnoreCase));

    /// <summary>What the screen shows for these address values: a tab, a period and the bucket history's bucket.</summary>
    public static ReportAddress Read(string? tabText, string? periodText, string? bucketText = null)
    {
        var tab = ParseTab(tabText);
        Guid? bucket = tab == ReportTab.Bucket && Guid.TryParseExact(bucketText, "D", out var id) ? id : null;
        return new ReportAddress(tab, ReportPeriod.FromAddress(periodText), bucket);
    }

    /// <summary>
    /// Whether the address must be replaced so it names what is shown. The monthly report has no <c>tab</c> (its month is checked by
    /// <see cref="ReportMonth.AddressNeedsCorrection"/>); the other tabs have their own value, the period where they have one (the
    /// allocation is a current figure), and the bucket history its bucket.
    /// </summary>
    public bool NeedsCorrection(string? tabText, string? periodText, string? bucketText = null)
    {
        if (Tab == ReportTab.Monthly)
        {
            return tabText is not null;
        }

        var period = Tab == ReportTab.Allocation ? null : Period.AddressValue;
        return !string.Equals(tabText, TabValue(Tab), StringComparison.Ordinal)
            || !string.Equals(periodText, period, StringComparison.Ordinal)
            || !string.Equals(bucketText, Bucket?.ToString("D"), StringComparison.Ordinal);
    }
}

/// <summary>The choice last made on each tab, so changing tabs keeps it (plan 2 step 24).</summary>
public sealed class ReportChoices
{
    private readonly Dictionary<ReportTab, ReportPeriod> periods = [];

    /// <summary>The bucket of the bucket history, if one was named.</summary>
    public Guid? Bucket { get; private set; }

    /// <summary>The series of plan versus actual, if one was shown; not part of the address.</summary>
    public PlanSeriesChoice? PlanSeries { get; set; }

    /// <summary>The period of <paramref name="tab"/>; one year until one was chosen.</summary>
    public ReportPeriod PeriodOf(ReportTab tab) => periods.GetValueOrDefault(tab, ReportPeriod.OneYear);

    /// <summary>Keeps what <paramref name="address"/> chooses for its tab.</summary>
    public void Take(ReportAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.Tab is ReportTab.NetWorth or ReportTab.Plans or ReportTab.Bucket)
        {
            periods[address.Tab] = address.Period;
        }

        if (address.Tab == ReportTab.Bucket)
        {
            Bucket = address.Bucket;
        }
    }

    /// <summary>The address of <paramref name="tab"/> with its choices; for the monthly report the bare screen (its month is added by the caller).</summary>
    public string AddressOf(ReportTab tab) => tab switch
    {
        ReportTab.Monthly => ReportsLinks.Reports,
        ReportTab.NetWorth => ReportsLinks.NetWorth(PeriodOf(tab)),
        ReportTab.Plans => ReportsLinks.Plans(PeriodOf(tab)),
        ReportTab.Allocation => ReportsLinks.Allocation,
        ReportTab.Bucket => ReportsLinks.BucketHistory(Bucket, PeriodOf(tab)),
        _ => throw new ArgumentOutOfRangeException(nameof(tab), tab, "Unknown report tab."),
    };
}
