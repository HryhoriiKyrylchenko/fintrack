using System.Globalization;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Budget.Contracts.V1.Reports;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Formatting;
using FinTrack.Web.Forms;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;
using MudBlazor;

namespace FinTrack.Web.Reports;

/// <summary>
/// The monthly report as the page shows it (plan 2 step 9). Every figure is the Api's (<see cref="MonthlyReportDto"/>): this class adds,
/// subtracts and converts nothing; it words the headings, captions and points, and decides what is shown.
/// </summary>
/// <param name="report">The Api's report.</param>
public sealed class MonthlyReportView(MonthlyReportDto report)
{
    /// <summary>The reason the Api gives when a point's exchange rate is missing.</summary>
    public const string RateUnavailable = "fx.rate_unavailable";

    /// <summary>The Api's report.</summary>
    public MonthlyReportDto Report => report;

    /// <summary>The month reported.</summary>
    public YearMonth Month => report.Month;

    /// <summary>The current month in the owner's time zone, from the day the report was made.</summary>
    public YearMonth CurrentMonth => YearMonth.FromDate(report.KnownOn);

    /// <summary>Whether the report is of the current month: it then runs from the first day through today.</summary>
    public bool IsCurrentMonth => report.Month == CurrentMonth;

    /// <summary>Whether there is nothing to report: no currency held money or moved any in the month.</summary>
    public bool IsEmpty => report.Currencies.Count == 0;

    /// <summary>The currency sections, in the Api's order (the reporting currency first).</summary>
    public IReadOnlyList<MonthlySectionView> Sections { get; } = [.. report.Currencies.Select(section => new MonthlySectionView(section))];

    /// <summary>The heading: the month, or "&lt;month&gt; so far" for the current month.</summary>
    public string Heading(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        var month = MonthText.Format(report.Month, culture);
        return IsCurrentMonth ? localizer["Reports.Monthly.HeadingSoFar", month] : month;
    }

    /// <summary>The captions under the heading: "as known on", and for the current month the days it runs through.</summary>
    public IReadOnlyList<string> Captions(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);

        var knownOn = ReportText.KnownOn(report.KnownOn, localizer, culture);
        return IsCurrentMonth
            ? [knownOn, localizer["Reports.Monthly.SoFar", Day(report.Month.FirstDay, culture), Day(report.KnownOn, culture)]]
            : [knownOn];
    }

    /// <summary>The label of the start point: "Start (&lt;day&gt;)", the last day of the previous month.</summary>
    public string StartLabel(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer["Reports.Monthly.Start", Day(report.StartDay, culture)];
    }

    /// <summary>The label of the end point: "End of month (&lt;day&gt;)", or "Today (&lt;day&gt;)" for the current month.</summary>
    public string EndLabel(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer[IsCurrentMonth ? "Reports.Monthly.Today" : "Reports.Monthly.End", Day(report.EndDay, culture)];
    }

    /// <summary>The converted net worth at the start, with its note.</summary>
    public ReportPoint Start(IStringLocalizer<SharedResource> localizer, CultureInfo culture) => Point(report.Reporting.Start, report.StartDay, localizer, culture);

    /// <summary>The converted net worth at the end, with its note.</summary>
    public ReportPoint End(IStringLocalizer<SharedResource> localizer, CultureInfo culture) => Point(report.Reporting.End, report.EndDay, localizer, culture);

    /// <summary>
    /// The converted change, signed, with its note: that it includes the movement of the rates (only when a rate was used), or why it is
    /// not shown (the Api gives it only when both points have an amount).
    /// </summary>
    public ReportPoint Change(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        if (report.Reporting.Change is not { } change)
        {
            return new ReportPoint(null, localizer["Reports.Monthly.ChangeUnavailable"]);
        }

        var rated = report.Reporting.Start.RateDate is not null || report.Reporting.End.RateDate is not null;
        return new ReportPoint(change, rated ? localizer["Reports.Monthly.ChangeIncludesRates"].Value : null);
    }

    /// <summary>The title of the converted summary: "Net worth in &lt;reporting currency&gt;".</summary>
    public string SummaryTitle(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer["Reports.Monthly.Summary.Title", report.ReportingCurrency.Code];
    }

    /// <summary>The empty state's title: "Nothing to report for &lt;month&gt;".</summary>
    public string EmptyTitle(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer["Reports.Monthly.Empty.Title", MonthText.Format(report.Month, culture)];
    }

    /// <summary>The empty state's action: "Show &lt;current month&gt;" for a past month, "Add an entry" for the current one.</summary>
    public string EmptyActionText(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return IsCurrentMonth
            ? localizer["Reports.Monthly.Empty.AddEntry"]
            : localizer["Reports.Monthly.Empty.ShowCurrent", MonthText.Format(CurrentMonth, culture)];
    }

    /// <summary>Where the empty state's action leads: the current month's report, or the entry form for the current month.</summary>
    public string EmptyActionHref(string start) => IsCurrentMonth ? new FormLink("entries/new").From(start) : ReportsLinks.Monthly(CurrentMonth);

    /// <summary>The accessible name of "Export CSV": "Export CSV for &lt;month&gt;", starting with the visible label.</summary>
    public string ExportName(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer["Reports.Monthly.ExportNamed", MonthText.Format(report.Month, culture)];
    }

    /// <summary>A day in the owner's short date.</summary>
    internal static string Day(DateOnly day, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return day.ToString("d", culture);
    }

    private static ReportPoint Point(ConvertedTotalDto point, DateOnly day, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);

        if (point.Amount is { } amount)
        {
            return new ReportPoint(
                amount,
                point.RateDate is { } rateDate ? localizer["Reports.Monthly.RatesOf", Day(rateDate, culture)] : localizer["Reports.Monthly.NoConversion"]);
        }

        var reason = point.UnavailableReason ?? RateUnavailable;
        return new ReportPoint(
            null,
            reason == RateUnavailable ? localizer["Reports.Monthly.RateGap", Day(day, culture)] : SharedResource.ErrorText(localizer, reason));
    }
}

/// <summary>A converted point of the summary: its amount, or none (then the page shows "Not available" with a warning icon), and its note.</summary>
/// <param name="Amount">The Api's amount, or <c>null</c> when it gave none.</param>
/// <param name="Note">The sentence under it, or <c>null</c> without one.</param>
public sealed record ReportPoint(Money? Amount, string? Note)
{
    /// <summary>Whether the point has no amount.</summary>
    public bool IsUnavailable => Amount is null;
}

/// <summary>One figure of a currency section.</summary>
/// <param name="LabelKey">The resource key of its label.</param>
/// <param name="Amount">The Api's amount, unsigned as the Api gives it.</param>
/// <param name="IsPart">Whether it is a part of the line above ("of which ..."), shown indented.</param>
public sealed record ReportLine(string LabelKey, Money Amount, bool IsPart = false);

/// <summary>A group of figures under a heading.</summary>
/// <param name="TitleKey">The resource key of the heading.</param>
/// <param name="Lines">The figures, every one shown, zeros included.</param>
public sealed record ReportLineGroup(string TitleKey, IReadOnlyList<ReportLine> Lines);

/// <summary>One currency's month as the page shows it. Every amount is the Api's.</summary>
/// <param name="section">The Api's section.</param>
public sealed class MonthlySectionView(MonthlyCurrencySectionDto section)
{
    /// <summary>The Api's section.</summary>
    public MonthlyCurrencySectionDto Section => section;

    /// <summary>The section's currency.</summary>
    public Currency Currency => section.Currency;

    /// <summary>The figures in their groups, in the page's order (DESIGN: income and spending, between buckets, loans, opening balances and adjustments).</summary>
    public IReadOnlyList<ReportLineGroup> Groups { get; } =
    [
        new("Reports.Monthly.Group.IncomeAndSpending",
        [
            new("Reports.Monthly.Line.Income", section.Income),
            new("Reports.Monthly.Line.Spends", section.Spends),
        ]),
        new("Reports.Monthly.Group.BetweenBuckets",
        [
            new("Reports.Monthly.Line.TransfersIn", section.TransfersIn),
            new("Reports.Monthly.Line.TransfersOut", section.TransfersOut),
        ]),
        new("Reports.Monthly.Group.Loans",
        [
            new("Reports.Monthly.Line.LoansOpened", section.LoansOpened),
            new("Reports.Monthly.Line.LoansOpenedToOutside", section.LoansOpenedToOutside, IsPart: true),
            new("Reports.Monthly.Line.LoansRepaid", section.LoansRepaid),
            new("Reports.Monthly.Line.LoansRepaidFromOutside", section.LoansRepaidFromOutside, IsPart: true),
        ]),
        new("Reports.Monthly.Group.OpeningAndAdjustments",
        [
            new("Reports.Monthly.Line.OpeningBalances", section.OpeningBalances),
            new("Reports.Monthly.Line.AdjustmentsUp", section.AdjustmentsUp),
            new("Reports.Monthly.Line.AdjustmentsDown", section.AdjustmentsDown),
        ]),
    ];

    /// <summary>The plans of the currency, in the Api's order.</summary>
    public IReadOnlyList<MonthlyPlanRow> Plans { get; } = [.. section.Plans.Select(plan => new MonthlyPlanRow(plan))];

    /// <summary>The arrow of the change in net worth: up for a rise, down for a fall, none when it is zero.</summary>
    public string? ChangeIcon => section.NetWorthChange.Amount switch
    {
        > 0m => Icons.Material.Outlined.ArrowUpward,
        < 0m => Icons.Material.Outlined.ArrowDownward,
        _ => null,
    };

    /// <summary>The colour of the change (DESIGN 6, with its sign and arrow): success for a rise, error for a fall.</summary>
    public Color ChangeColor => section.NetWorthChange.Amount switch
    {
        > 0m => Color.Success,
        < 0m => Color.Error,
        _ => Color.Default,
    };

    /// <summary>"About &lt;amount&gt; at the rate of &lt;date&gt;" (<c>Reports.Monthly.Converted</c>) under the start, or <c>null</c> when the Api gives no conversion.</summary>
    public string? StartConversionText(IStringLocalizer<SharedResource> localizer, CultureInfo culture) => ConversionText(section.StartConversion, localizer, culture);

    /// <summary>The same under the end.</summary>
    public string? EndConversionText(IStringLocalizer<SharedResource> localizer, CultureInfo culture) => ConversionText(section.EndConversion, localizer, culture);

    /// <summary>"Waived shortfalls in the month: &lt;amount&gt;" under the plans.</summary>
    public string WaivedText(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer["Reports.Monthly.Plans.Waived", MoneyFormatter.Format(section.Waived, culture)];
    }

    private static string? ConversionText(ConversionDto? conversion, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        return conversion is null
            ? null
            : localizer["Reports.Monthly.Converted", MoneyFormatter.Format(conversion.Amount, culture), MonthlyReportView.Day(conversion.RateDate, culture)].Value;
    }
}

/// <summary>One plan's month as the page shows it: named by its bucket and linked to its page.</summary>
/// <param name="plan">The Api's row.</param>
public sealed class MonthlyPlanRow(MonthlyPlanDto plan)
{
    /// <summary>The Api's row.</summary>
    public MonthlyPlanDto Plan => plan;

    /// <summary>The plan's name on this screen: its bucket's name.</summary>
    public string Name => plan.BucketName;

    /// <summary>The plan's page.</summary>
    public string Href => ReportsLinks.Plan(plan.PlanId);

    /// <summary>The resource key of the pause covering the month ("Paused - end moves", "Skipped - end stays"), or <c>null</c> without one.</summary>
    public string? PauseLabelKey => PauseLabelKeyOf(plan.Paused);

    /// <summary>The icon of that label, as on the plan's page.</summary>
    public string? PauseIcon => plan.Paused switch
    {
        PauseMode.Shift => Icons.Material.Outlined.PauseCircle,
        PauseMode.Skip => Icons.Material.Outlined.SkipNext,
        null => null,
        _ => throw new ArgumentOutOfRangeException(nameof(plan), plan.Paused, "Unknown pause mode."),
    };

    /// <summary>The resource key of a pause mode's label, or <c>null</c> for none.</summary>
    public static string? PauseLabelKeyOf(PauseMode? mode) => mode switch
    {
        PauseMode.Shift => "Plans.Period.Paused",
        PauseMode.Skip => "Plans.Period.Skipped",
        null => null,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown pause mode."),
    };
}
