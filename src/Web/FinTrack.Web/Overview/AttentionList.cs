using System.Globalization;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Loans;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Web.Buckets;
using FinTrack.Web.Formatting;
using FinTrack.Web.Forms;
using FinTrack.Web.Loans;
using FinTrack.Web.Plans;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;
using MudBlazor;

namespace FinTrack.Web.Overview;

/// <summary>
/// "Needs attention" on the Overview (plan 1b step 16): the Api's items in the Api's order, each named as the Plans and Loans screens
/// name its plan or loan. When the plan, the loan or the buckets could not be read, the item still shows, named by its bucket (the
/// overview's own names), and <see cref="UsesFallbackNames"/> says so. Nothing is computed here: amounts and months are the Api's.
/// </summary>
public sealed class AttentionList
{
    private AttentionList(IReadOnlyList<AttentionItem> items) => Items = items;

    /// <summary>The items in the Api's order.</summary>
    public IReadOnlyList<AttentionItem> Items { get; }

    /// <summary>Whether nothing needs attention (the section is hidden).</summary>
    public bool IsEmpty => Items.Count == 0;

    /// <summary>Whether an item is named by its bucket only, because its plan, its loan or the bucket list was not available.</summary>
    public bool UsesFallbackNames => Items.Any(item => item.IsFallback);

    /// <summary>The list for <paramref name="items"/>.</summary>
    /// <param name="items">The overview's items.</param>
    /// <param name="summaries">The overview's bucket summaries, which name a bucket when the bucket list is missing.</param>
    /// <param name="plans">The owner's plans, or <c>null</c> when they could not be read.</param>
    /// <param name="loans">The owner's loans, or <c>null</c> when they could not be read.</param>
    /// <param name="buckets">The owner's buckets, archived ones included, or <c>null</c> when they could not be read.</param>
    public static AttentionList From(
        IReadOnlyList<AttentionItemDto> items,
        IReadOnlyList<BucketSummaryDto> summaries,
        IReadOnlyList<PlanDto>? plans,
        IReadOnlyList<LoanDto>? loans,
        IReadOnlyList<BucketDto>? buckets)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(summaries);

        var bucketsById = buckets?.ToDictionary(bucket => bucket.Id);
        return new AttentionList([.. items.Select(item => new AttentionItem(item, PlanRowOf(item, plans, bucketsById), LoanRowOf(item, loans, bucketsById), summaries))]);
    }

    private static PlanRow? PlanRowOf(AttentionItemDto item, IReadOnlyList<PlanDto>? plans, IReadOnlyDictionary<Guid, BucketDto>? buckets) =>
        item.PlanId is { } id
        && plans?.FirstOrDefault(plan => plan.Id == id) is { } found
        && buckets is not null
        && buckets.TryGetValue(found.BucketId, out var bucket)
            ? new PlanRow(found, bucket)
            : null;

    private static LoanRow? LoanRowOf(AttentionItemDto item, IReadOnlyList<LoanDto>? loans, IReadOnlyDictionary<Guid, BucketDto>? buckets) =>
        item.LoanId is { } id && loans?.FirstOrDefault(loan => loan.Id == id) is { } found && buckets is not null
            ? new LoanRow(found, buckets)
            : null;
}

/// <summary>One line of "Needs attention": its text, its icon, the link to its plan or loan, and the one action its kind offers.</summary>
public sealed class AttentionItem
{
    private readonly AttentionItemDto item;
    private readonly PlanRow? plan;
    private readonly LoanRow? loan;
    private readonly IReadOnlyList<BucketSummaryDto> summaries;

    internal AttentionItem(AttentionItemDto item, PlanRow? plan, LoanRow? loan, IReadOnlyList<BucketSummaryDto> summaries)
    {
        this.item = item;
        this.plan = plan;
        this.loan = loan;
        this.summaries = summaries;
    }

    /// <summary>What the item is about.</summary>
    public AttentionKind Kind => item.Kind;

    /// <summary>Whether the plan or loan could not be read, so the item is named by its bucket.</summary>
    public bool IsFallback => IsLoan ? loan is null : plan is null;

    /// <summary>The icon: a warning for a shortfall and a loan behind, a flag for a goal reached (never colour alone).</summary>
    public string Icon => Kind == AttentionKind.LimitReached ? Icons.Material.Outlined.Flag : Icons.Material.Outlined.WarningAmber;

    /// <summary>The colour that goes with <see cref="Icon"/>.</summary>
    public Color Color => Kind == AttentionKind.LimitReached ? Color.Success : Color.Warning;

    /// <summary>The route of the plan, or of the loans (there is no page for one loan); <c>null</c> when the item names neither.</summary>
    public string? LinkHref => IsLoan ? (item.LoanId is null ? null : "loans") : (item.PlanId is { } id ? $"plans/{id:D}" : null);

    /// <summary>The resource key of the link's text.</summary>
    public string LinkTextKey => IsLoan ? "Overview.Attention.OpenLoans" : "Overview.Attention.OpenPlan";

    /// <summary>The route of the action: contribute to a plan with a shortfall, repay a loan that is behind; <c>null</c> for a goal reached.</summary>
    public FormLink? ActionHref => Kind switch
    {
        AttentionKind.PlanShortfall when item.PlanId is { } planId => PlanRow.ContributeHrefFor(item.BucketId, planId),
        AttentionKind.RepaymentBehind when item.LoanId is { } loanId => LoanRow.RepayHrefFor(loanId),
        _ => null,
    };

    /// <summary>The resource key of the action's text, or <c>null</c> without an action.</summary>
    public string? ActionTextKey => ActionHref is null ? null : Kind == AttentionKind.RepaymentBehind ? "Loans.Repay" : "Plans.Action.Contribute";

    private bool IsLoan => Kind == AttentionKind.RepaymentBehind;

    /// <summary>The item in one line, from one template per kind.</summary>
    public string Text(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);

        var amount = MoneyFormatter.Format(item.Amount, culture);
        var since = MonthText.Format(item.Since, culture);
        return Kind switch
        {
            AttentionKind.PlanShortfall => localizer["Overview.Attention.PlanShortfall", Name(localizer, culture), amount, since],
            AttentionKind.RepaymentBehind => localizer["Overview.Attention.RepaymentBehind", Name(localizer, culture), amount, since],
            _ => localizer["Overview.Attention.LimitReached", Name(localizer, culture), amount, since],
        };
    }

    // The plan or loan as its own screen names it; by its bucket when it could not be read.
    private string Name(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        if (IsLoan)
        {
            return loan?.Describe(localizer, culture) ?? localizer["Overview.Attention.Fallback.Loan", BucketName(localizer)];
        }

        return plan?.Describe(localizer, culture) ?? localizer["Overview.Attention.Fallback.Plan", BucketName(localizer)];
    }

    private string BucketName(IStringLocalizer<SharedResource> localizer) =>
        summaries.FirstOrDefault(summary => summary.Id == item.BucketId) is { } summary
            ? BucketNames.Display(summary.Name, summary.Currency, localizer)
            : localizer["Journal.UnknownBucket"];
}
