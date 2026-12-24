using System.Globalization;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Web.Api;
using FinTrack.Web.Buckets;
using FinTrack.Web.Formatting;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Overview;

/// <summary>The overview endpoint of the Api (<c>GET /api/v1/overview</c>), through <see cref="ApiClient"/>.</summary>
public sealed class OverviewClient(ApiClient api)
{
    /// <summary>Totals and one summary per active bucket; <c>settings.not_found</c> before the first run.</summary>
    public Task<ApiResult<BudgetOverviewDto>> GetAsync(CancellationToken cancellationToken) =>
        api.GetAsync<BudgetOverviewDto>("v1/overview", cancellationToken);
}

/// <summary>
/// What the Overview page shows (plan 1a step 15, DESIGN 8): the total in the reporting currency as the key
/// figure with its rate date (DESIGN 6, 13.4), or the reason it is missing; the total of every currency when
/// there is more than the reporting one; and one card per bucket. Nothing is computed here: every figure is
/// the Api's, so the page shows exactly what the read contract says.
/// </summary>
public sealed class OverviewView
{
    private OverviewView(BudgetOverviewDto overview, IReadOnlyList<OverviewCard> cards)
    {
        ReportingCurrency = overview.ReportingCurrency;
        Total = overview.ReportingTotal.Amount;
        RateDate = overview.ReportingTotal.Amount is null ? null : overview.ReportingTotal.RateDate;
        TotalUnavailableReason = overview.ReportingTotal.UnavailableReason;
        CurrencyTotals = overview.Totals;
        Cards = cards;
    }

    /// <summary>The owner's reporting currency.</summary>
    public Currency ReportingCurrency { get; }

    /// <summary>Everything in the reporting currency, or <c>null</c> when a rate is missing.</summary>
    public Money? Total { get; }

    /// <summary>The oldest rate date behind <see cref="Total"/>; <c>null</c> when nothing was converted.</summary>
    public DateOnly? RateDate { get; }

    /// <summary>The error code that explains a missing <see cref="Total"/> (<c>fx.rate_unavailable</c>), or <c>null</c>.</summary>
    public string? TotalUnavailableReason { get; }

    /// <summary>The total of each currency, reporting currency first, each in its own currency.</summary>
    public IReadOnlyList<CurrencyTotalDto> CurrencyTotals { get; }

    /// <summary>
    /// Whether the currency totals are worth showing: only when a currency other than the reporting one has
    /// buckets; otherwise they would repeat <see cref="Total"/>.
    /// </summary>
    public bool ShowCurrencyTotals => CurrencyTotals.Any(total => total.Currency != ReportingCurrency);

    /// <summary>One card per active bucket in the Api's order; an <c>Unallocated</c> bucket only while it holds money.</summary>
    public IReadOnlyList<OverviewCard> Cards { get; }

    /// <summary>Whether there is nothing to show yet: no bucket of the owner and no money waiting in <c>Unallocated</c>.</summary>
    public bool IsEmpty => Cards.Count == 0;

    /// <summary>The view of <paramref name="overview"/>.</summary>
    public static OverviewView From(BudgetOverviewDto overview)
    {
        ArgumentNullException.ThrowIfNull(overview);

        // The overview lists every active bucket in creation order, which is what the colours go by.
        var colours = CategoryColours.OfActive(overview.Buckets.Select(bucket => (bucket.Id, bucket.SystemRole)));
        IReadOnlyList<OverviewCard> cards =
        [
            .. overview.Buckets
                .Where(bucket => bucket.SystemRole == BucketSystemRole.None || bucket.Available.Amount != 0m)
                .Select(bucket => new OverviewCard(bucket, colours.Of(bucket.Id))),
        ];

        return new OverviewView(overview, cards);
    }
}

/// <summary>One bucket's card on the Overview.</summary>
/// <param name="Bucket">The bucket and its balances.</param>
/// <param name="Colour">The bucket's category colour, grey without one (DESIGN 4).</param>
public sealed record OverviewCard(BucketSummaryDto Bucket, string Colour)
{
    /// <summary>Resource key of the label of a savings bucket's figure.</summary>
    public const string AvailableKey = "Overview.Available";

    /// <summary>Resource key of the label of an investment bucket's figure: the net invested amount (no market value before phase 3).</summary>
    public const string InvestedKey = "Overview.Invested";

    /// <summary>The figure the card shows: <c>Available</c> (for an investment bucket the net invested amount, which may be below zero).</summary>
    public Money Amount => Bucket.Available;

    /// <summary>The resource key of the figure's label.</summary>
    public string AmountLabelKey => Bucket.Kind == BucketKind.Investment ? InvestedKey : AvailableKey;

    private bool IsUserBucket => Bucket.SystemRole == BucketSystemRole.None;

    /// <summary>The limit in force, or <c>null</c> without one; an <c>Unallocated</c> card never shows one.</summary>
    public Money? Limit => IsUserBucket ? Bucket.Limit : null;

    /// <summary>Whether the card shows progress to a limit.</summary>
    public bool ShowLimit => Limit is not null;

    /// <summary>Whether the goal is reached: the Api's <c>limitReached</c>, never read off the bar.</summary>
    public bool GoalReached => ShowLimit && Bucket.LimitReached;

    /// <summary>
    /// The bar's fill, for display only: what is saved (<c>NetContributed</c>) over the limit, rounded down to a whole percent and held
    /// between 0 and 100, so a bucket just under its limit never looks full.
    /// </summary>
    public int LimitPercent =>
        Limit is { } limit && limit.Amount > 0m
            ? (int)Math.Clamp(Math.Floor(Bucket.NetContributed.Amount / limit.Amount * 100m), 0m, 100m)
            : 0;

    /// <summary>"250,00 PLN of 1000,00 PLN": what is saved towards the limit; also the bar's <c>aria-valuetext</c>.</summary>
    public string LimitProgressText(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        return Limit is { } limit
            ? localizer["Overview.Limit.Progress", MoneyFormatter.Format(Bucket.NetContributed, culture), MoneyFormatter.Format(limit, culture)]
            : string.Empty;
    }

    /// <summary>Whether the card shows the goal date's lines: with a limit that is not reached yet and a goal date.</summary>
    public bool ShowGoal => ShowLimit && !Bucket.LimitReached && Bucket.Goal is not null;

    /// <summary>
    /// "X a month to reach Y by June 2027", with the Api's monthly figure; without one the goal date has passed. Empty without a goal to
    /// show.
    /// </summary>
    public string GoalText(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        if (!ShowGoal)
        {
            return string.Empty;
        }

        var month = MonthText.Format(Bucket.Goal!.TargetMonth, culture);
        return Bucket.Goal.RequiredMonthly is { } monthly
            ? localizer["Overview.Goal.Monthly", MoneyFormatter.Format(monthly, culture), MoneyFormatter.Format(Limit!, culture), month]
            : localizer["Overview.Goal.Passed", month];
    }

    /// <summary>Whether the plans reach the limit only after the goal date, or never.</summary>
    public bool GoalForecastWarns =>
        ShowGoal && (Bucket.Goal!.ForecastMonth is not { } forecast || forecast > Bucket.Goal.TargetMonth);

    /// <summary>When the plans reach the limit (the Api's forecast), compared with the goal date. Empty without a goal to show.</summary>
    public string GoalForecastText(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        if (!ShowGoal)
        {
            return string.Empty;
        }

        return Bucket.Goal!.ForecastMonth is { } forecast
            ? localizer[GoalForecastWarns ? "Overview.Goal.Late" : "Overview.Goal.OnTrack", MonthText.Format(forecast, culture)]
            : localizer["Overview.Goal.Never"];
    }

    /// <summary>What the bucket's plans ask for now (the Api's figure).</summary>
    public Money DueByPlans => Bucket.DueByPlans;

    /// <summary>Whether plans ask for anything now.</summary>
    public bool ShowDueByPlans => IsUserBucket && Bucket.DueByPlans.Amount > 0m;

    /// <summary>"Due by plans: X".</summary>
    public string DueByPlansText(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        return localizer["Overview.DueByPlans", MoneyFormatter.Format(Bucket.DueByPlans, culture)];
    }

    /// <summary>The part of <see cref="DueByPlans"/> from months before the current one (the Api's figure).</summary>
    public Money Shortfall => Bucket.Shortfall;

    /// <summary>Whether the plans have a shortfall.</summary>
    public bool ShowShortfall => IsUserBucket && Bucket.Shortfall.Amount > 0m;

    /// <summary>Whether money is lent out: at least one open loan.</summary>
    public bool ShowLentOut => IsUserBucket && Bucket.OpenLoans > 0;

    /// <summary>The accessible name of the "View loans" link: whose loans (the bucket).</summary>
    public string LentOutLinkLabel(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer["Overview.LentOut.LinkNamed", BucketNames.Display(Bucket.Name, Bucket.Currency, localizer)];
    }

    /// <summary>"Lent out: X in 3 loans" (one template for a single loan).</summary>
    public string LentOutText(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        var lent = MoneyFormatter.Format(Bucket.OutstandingPrincipal, culture);
        return Bucket.OpenLoans == 1
            ? localizer["Overview.LentOut.One", lent]
            : localizer["Overview.LentOut.Many", lent, Bucket.OpenLoans.ToString(culture)];
    }

    /// <summary>Whether the card has anything under its figure.</summary>
    public bool HasExtras => ShowLimit || ShowDueByPlans || ShowShortfall || ShowLentOut;
}
