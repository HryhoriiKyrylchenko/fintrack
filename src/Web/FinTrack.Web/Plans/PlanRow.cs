using System.Globalization;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Buckets;
using FinTrack.Web.Formatting;
using FinTrack.Web.Forms;
using FinTrack.Web.Journal;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Plans;

/// <summary>
/// One plan as the Plans screens read it (plan 1b step 14): its bucket by name, the plan in one line, its months in words, and
/// which actions the screen offers. Plans have no name, so <see cref="Describe"/> names one by its bucket, amount and first
/// month. The Web app computes no figure: amount, due, shortfall and status are the Api's.
/// </summary>
/// <param name="plan">The plan.</param>
/// <param name="bucket">The plan's bucket, archived or not; <c>null</c> when the owner's bucket list does not have it.</param>
public sealed class PlanRow(PlanDto plan, BucketDto? bucket)
{
    /// <summary>The plan.</summary>
    public PlanDto Plan { get; } = plan ?? throw new ArgumentNullException(nameof(plan));

    /// <summary>The plan's bucket, or <c>null</c> when unknown.</summary>
    public BucketDto? Bucket { get; } = bucket;

    /// <summary>Whether the plan's last month has passed; it may still have a shortfall.</summary>
    public bool IsEnded => Plan.Status == PlanStatus.Ended;

    /// <summary>Whether a new monthly amount can be offered: not for an ended plan (the server refuses it with <c>plan.ended</c>).</summary>
    public bool CanChangeAmount => !IsEnded;

    /// <summary>Whether a new pause can be offered (the detail page): any plan that is not ended; a pause may start after one that covers the current month, and the overlap check guards the rest.</summary>
    public bool CanPause => !IsEnded;

    /// <summary>Whether the list offers "Pause": as <see cref="CanPause"/>, but not while a pause covers the current month, where the list offers "Resume" instead.</summary>
    public bool CanPauseFromList => CanPause && Plan.CurrentPause is null;

    /// <summary>Whether a shortfall can be waived: only with one to waive.</summary>
    public bool CanWaive => Plan.Shortfall.Amount > 0m;

    /// <summary>Whether there is a shortfall to show.</summary>
    public bool HasShortfall => CanWaive;

    /// <summary>Whether "Contribute" is offered: a plan that is not ended, or an ended one that still has a shortfall to pay (the entry form offers the same plans).</summary>
    public bool CanContribute => !IsEnded || HasShortfall;

    /// <summary>The "Add entry" form for a deposit into the plan's bucket that pays this plan; the amount is left for the owner.</summary>
    public FormLink ContributeHref => ContributeHrefFor(Plan.BucketId, Plan.Id);

    /// <summary>The "Add entry" form for a deposit into <paramref name="bucketId"/> that pays the plan <paramref name="planId"/>.</summary>
    public static FormLink ContributeHrefFor(Guid bucketId, Guid planId) => new FormLink($"entries/new?kind=deposit&bucket={bucketId:D}&plan={planId:D}");

    /// <summary>The Journal filtered to this plan.</summary>
    public string JournalHref => (JournalFilter.None with { PlanId = Plan.Id }).Href;

    /// <summary>Whether something was paid beyond what accrued so far.</summary>
    public bool HasPrepaid => Plan.Prepaid.Amount > 0m;

    /// <summary>The plan built from a detail answer, so the dialogs take one type.</summary>
    public static PlanRow FromDetail(PlanDetailDto detail, BucketDto? bucket)
    {
        ArgumentNullException.ThrowIfNull(detail);
        return new PlanRow(
            new PlanDto(detail.Id, detail.BucketId, detail.Amount, detail.ValidFrom, detail.ValidTo, detail.EffectiveEnd, detail.Status, detail.DueNow, detail.Shortfall, detail.Prepaid, detail.CurrentPause),
            bucket);
    }

    /// <summary>
    /// The plans grouped by bucket: the groups in the order of <paramref name="buckets"/> (the Buckets screen's), the plans of a
    /// group in the Api's order; plans of a bucket the list does not have come last, in the order they appear.
    /// </summary>
    public static IReadOnlyList<PlanGroup> Group(IReadOnlyList<PlanDto> plans, IReadOnlyList<BucketDto> buckets)
    {
        ArgumentNullException.ThrowIfNull(plans);
        ArgumentNullException.ThrowIfNull(buckets);

        var byBucket = plans.ToLookup(plan => plan.BucketId);
        var groups = new List<PlanGroup>();
        foreach (var bucket in buckets.Where(bucket => byBucket.Contains(bucket.Id)))
        {
            groups.Add(new PlanGroup(bucket.Id, bucket, [.. byBucket[bucket.Id].Select(plan => new PlanRow(plan, bucket))]));
        }

        foreach (var unknown in plans.Select(plan => plan.BucketId).Distinct().Where(id => buckets.All(bucket => bucket.Id != id)))
        {
            groups.Add(new PlanGroup(unknown, null, [.. byBucket[unknown].Select(plan => new PlanRow(plan, null))]));
        }

        return groups;
    }

    /// <summary>The bucket's name for the owner, or "Unknown bucket".</summary>
    public string BucketName(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return Bucket is { } known ? BucketNames.Display(known, localizer) : localizer["Journal.UnknownBucket"];
    }

    /// <summary>The plan in one line, for a dialog title, the waive confirmation and a button's <c>aria-label</c>: bucket, amount a month and first month.</summary>
    public string Describe(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        return localizer["Plans.Line", BucketName(localizer), MoneyFormatter.Format(Plan.Amount, culture), MonthText.Format(Plan.ValidFrom, culture)];
    }

    /// <summary>The plan without its bucket, for a list under the bucket's own heading: amount a month and first month.</summary>
    public string ShortLine(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        return localizer["Plans.Bulk.PlanLine", MoneyFormatter.Format(Plan.Amount, culture), MonthText.Format(Plan.ValidFrom, culture)];
    }

    /// <summary>
    /// The months the plan accrues in, as defined: "Plan months: November 2026 to March 2027", or "Plan months: from November 2026,
    /// no end". Labelled, because it stands under the status: "Paused" above bare months reads as a pause from the first of them.
    /// </summary>
    public string MonthsText(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        return Plan.ValidTo is { } to
            ? localizer["Plans.PlanMonths", MonthText.Format(Plan.ValidFrom, culture), MonthText.Format(to, culture)]
            : localizer["Plans.PlanMonths.NoEnd", MonthText.Format(Plan.ValidFrom, culture)];
    }

    /// <summary>The last month the plan accrues in after shift pauses; "No end", or "Not known yet" while a shift pause has no last month.</summary>
    public string LastMonthText(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);
        return (Plan.ValidTo, Plan.EffectiveEnd) switch
        {
            (null, _) => localizer["Plans.LastMonth.None"],
            (_, null) => localizer["Plans.LastMonth.Unknown"],
            (_, { } end) => MonthText.Format(end, culture),
        };
    }

    /// <summary>The pause that covers the current month, in words, or <c>null</c>.</summary>
    public string? CurrentPauseText(IStringLocalizer<SharedResource> localizer, CultureInfo culture) =>
        Plan.CurrentPause is { } pause ? PlanPauses.Describe(pause, localizer, culture) : null;

    /// <summary>The pause that can be resumed from the list: the one covering the current month, if <see cref="PlanPauses.CanResume"/> allows.</summary>
    public PlanPauseDto? ResumablePause(YearMonth current) =>
        Plan.CurrentPause is { } pause && PlanPauses.CanResume(pause, current) ? pause : null;
}

/// <summary>The plans of one bucket, under the bucket's name.</summary>
/// <param name="BucketId">The bucket's ID.</param>
/// <param name="Bucket">The bucket, or <c>null</c> when the owner's list does not have it.</param>
/// <param name="Rows">Its plans in the Api's order.</param>
public sealed record PlanGroup(Guid BucketId, BucketDto? Bucket, IReadOnlyList<PlanRow> Rows)
{
    /// <summary>The section heading: the bucket's name, or "Unknown bucket".</summary>
    public string Name(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return Bucket is { } known ? BucketNames.Display(known, localizer) : localizer["Journal.UnknownBucket"];
    }
}

/// <summary>What the screens say and offer for a pause.</summary>
public static class PlanPauses
{
    /// <summary>The first month to pay again that a resume starts with: the current month when the pause began earlier, otherwise the month after its start.</summary>
    public static YearMonth DefaultResumeFrom(PlanPauseDto pause, YearMonth current)
    {
        ArgumentNullException.ThrowIfNull(pause);
        return pause.From < current ? current : pause.From.Next();
    }

    /// <summary>
    /// Whether resuming makes sense: the pause has no end, or it covers the current month and the default resume would shorten it.
    /// A pause that already ends in the month before the default resume would change nothing.
    /// </summary>
    public static bool CanResume(PlanPauseDto pause, YearMonth current)
    {
        ArgumentNullException.ThrowIfNull(pause);
        return pause.To is null || (pause.From <= current && current <= pause.To && pause.To > DefaultResumeFrom(pause, current).Previous());
    }

    /// <summary>The pause in one line: its months and what it does to the plan's end.</summary>
    public static string Describe(PlanPauseDto pause, IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(pause);
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(culture);

        var mode = localizer[pause.Mode == PauseMode.Shift ? "Plans.PauseMode.Shift.Short" : "Plans.PauseMode.Skip.Short"].Value;
        if (pause.To == pause.From)
        {
            return localizer["Plans.Pause.LineSingle", MonthText.Format(pause.From, culture), mode];
        }

        return pause.To is { } to
            ? localizer["Plans.Pause.Line", MonthText.Format(pause.From, culture), MonthText.Format(to, culture), mode]
            : localizer["Plans.Pause.LineOpen", MonthText.Format(pause.From, culture), mode];
    }
}
