using System.Globalization;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Entries;
using FinTrack.Web.Formatting;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Plans;

/// <summary>Why a plan is not offered for a bulk pause (C12: the server would refuse it).</summary>
public enum PauseIneligibility
{
    /// <summary>The owner's bucket list does not have the plan's bucket.</summary>
    BucketUnknown,

    /// <summary>The plan's bucket is archived (<c>bucket.archived</c>).</summary>
    BucketArchived,

    /// <summary>The plan has ended (<c>plan.ended</c>).</summary>
    Ended,

    /// <summary>Another pause of the plan shares a month with the chosen months (<c>plan.pause_overlaps</c>).</summary>
    Overlaps,
}

/// <summary>A plan and its pauses, which the list does not carry and the detail does.</summary>
/// <param name="Row">The plan with its bucket.</param>
/// <param name="Pauses">Every pause of the plan.</param>
public sealed record BulkPauseCandidate(PlanRow Row, IReadOnlyList<PlanPauseDto> Pauses);

/// <summary>One plan in the bulk pause list, as the chosen months and the owner's ticks leave it.</summary>
/// <param name="Row">The plan with its bucket.</param>
/// <param name="PauseId">The ID of the pause this plan would get; fixed for the life of the form.</param>
/// <param name="Reason">Why the plan cannot be paused, or <c>null</c> when it can.</param>
/// <param name="IsTicked">Whether the plan will be paused: eligible, and not unticked by the owner.</param>
public sealed record BulkPauseItem(PlanRow Row, Guid PauseId, PauseIneligibility? Reason, bool IsTicked)
{
    /// <summary>Whether the plan accepts the pause.</summary>
    public bool IsEligible => Reason is null;

    /// <summary>The reason in words, for the parenthesis of a summary line; "left unticked" for an eligible plan the owner left out.</summary>
    public string NotPausedReason(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer[ReasonKey];
    }

    /// <summary>The reason as a sentence of its own, for the caption under a disabled plan.</summary>
    public string NotPausedCaption(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer[ReasonKey + ".Caption"];
    }

    private string ReasonKey => Reason switch
    {
        PauseIneligibility.BucketUnknown => "Plans.Bulk.Reason.BucketUnknown",
        PauseIneligibility.BucketArchived => "Plans.Bulk.Reason.BucketArchived",
        PauseIneligibility.Ended => "Plans.Bulk.Reason.Ended",
        PauseIneligibility.Overlaps => "Plans.Bulk.Reason.Overlaps",
        _ => "Plans.Bulk.Reason.Unticked",
    };
}

/// <summary>
/// The "Pause plans" page (plan 2 step 11, C12): one set of months, one mode and today's date for every ticked plan, written as one
/// group (<c>PausePlans</c>), all or nothing. The plans of the chosen scope are listed; the ones the server would refuse by a rule
/// the Web can see (unknown or archived bucket, an ended plan, an overlapping pause) are listed too, unticked, with the reason.
/// Changing the months or the scope checks every plan again: a plan the owner unticked stays unticked, a plan that becomes eligible
/// is ticked. The months have no minimum: a past month is the server's to refuse (invariant 6), naming the plan.
/// </summary>
/// <remarks>
/// The group ID and one pause ID per plan are made once and stay through every edit and every send, so a send again after a lost
/// answer is a repeat that writes once (invariant 13). After a success the page is left, so a new pause gets new IDs.
/// </remarks>
public sealed class BulkPauseForm
{
    /// <summary>No plan is ticked.</summary>
    public const string PlansNone = "input.plans_none";

    /// <summary>More plans are ticked than one command takes (<see cref="PausePlansRequest.MaxLines"/>).</summary>
    public const string PlansTooMany = "input.plans_too_many";

    private readonly CultureInfo culture;
    private readonly Dictionary<Guid, Guid> pauseIds = [];
    private readonly HashSet<Guid> unticked = [];
    private IReadOnlyList<BulkPauseCandidate> candidates;
    private YearMonth from;
    private YearMonth? to;
    private PauseMode mode = PauseMode.Shift;
    private string? note;
    private Guid? scope;

    private BulkPauseForm(IReadOnlyList<BulkPauseCandidate> candidates, DateOnly today, CultureInfo culture, Guid? scope)
    {
        this.candidates = candidates;
        this.culture = culture;
        this.scope = scope;
        Today = today;
        from = YearMonth.FromDate(today);
    }

    /// <summary>The group of the entries; made once per form.</summary>
    public Guid GroupId { get; } = Guid.CreateVersion7();

    /// <summary>Today in the owner's time zone: the entries' date, shown and not editable.</summary>
    public DateOnly Today { get; }

    /// <summary>The month of <see cref="Today"/>.</summary>
    public YearMonth CurrentMonth => YearMonth.FromDate(Today);

    /// <summary>The plans the form knows, with their pauses, in the order they are shown (the scope picks among them).</summary>
    public IReadOnlyList<BulkPauseCandidate> Candidates => candidates;

    /// <summary>The refusal of the last send, or <c>null</c>; any change to the form clears it.</summary>
    public BulkRefusal? Refusal { get; private set; }

    /// <summary>The bucket whose plans are listed, or <c>null</c> for every plan.</summary>
    public Guid? Scope
    {
        get => scope;
        set
        {
            scope = value;
            Refusal = null;
        }
    }

    /// <summary>The first paused month; the current month to begin with.</summary>
    public YearMonth From
    {
        get => from;
        set
        {
            from = value;
            Refusal = null;
        }
    }

    /// <summary>The last paused month, or <c>null</c> to pause until changed.</summary>
    public YearMonth? To
    {
        get => to;
        set
        {
            to = value;
            Refusal = null;
        }
    }

    /// <summary>Whether paused months move each plan's end later or are dropped.</summary>
    public PauseMode Mode
    {
        get => mode;
        set
        {
            mode = value;
            Refusal = null;
        }
    }

    /// <summary>The optional note, copied to every entry.</summary>
    public string? Note
    {
        get => note;
        set
        {
            note = value;
            Refusal = null;
        }
    }

    /// <summary>The plans of the scope, with what the months and ticks make of them.</summary>
    public IReadOnlyList<BulkPauseItem> Items => [.. candidates.Where(InScope).Select(Evaluate)];

    /// <summary>The plans that will be paused, in the order they are shown.</summary>
    public IReadOnlyList<BulkPauseItem> Ticked => [.. Items.Where(item => item.IsTicked)];

    /// <summary>The plans of the scope that will not be paused, with the reason for each.</summary>
    public IReadOnlyList<BulkPauseItem> NotPaused => [.. Items.Where(item => !item.IsTicked)];

    /// <summary>Whether the last paused month precedes the first; the plans' overlap is not judged then.</summary>
    public bool MonthsInvalid => To < From;

    /// <summary>A form over <paramref name="candidates"/>, listing the plans of the bucket <paramref name="scope"/> (every plan when <c>null</c>).</summary>
    public static BulkPauseForm Create(IReadOnlyList<BulkPauseCandidate> candidates, DateOnly today, CultureInfo culture, Guid? scope = null)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(culture);
        return new BulkPauseForm(candidates, today, culture, scope);
    }

    /// <summary>Replaces the known plans, for example after those of a wider scope were loaded; ticks, months and IDs are kept.</summary>
    public void SetCandidates(IReadOnlyList<BulkPauseCandidate> value)
    {
        ArgumentNullException.ThrowIfNull(value);
        candidates = value;
        Refusal = null;
    }

    /// <summary>Ticks or unticks a plan; an ineligible plan stays unticked whatever is asked, but the choice is remembered.</summary>
    public void SetTicked(Guid planId, bool ticked)
    {
        if (ticked)
        {
            unticked.Remove(planId);
        }
        else
        {
            unticked.Add(planId);
        }

        Refusal = null;
    }

    /// <summary>What is wrong, by field; empty when the form can be sent.</summary>
    public IReadOnlyDictionary<string, ErrorInfo> Errors
    {
        get
        {
            var errors = new Dictionary<string, ErrorInfo>(StringComparer.Ordinal);
            if (MonthsInvalid)
            {
                errors[PlanField.To] = new ErrorInfo(PlanCodes.MonthsInvalid, new Dictionary<string, string>());
            }

            if (!string.IsNullOrEmpty(Note) && !EntryFormModel.IsValidNote(Note))
            {
                errors[PlanField.Note] = new ErrorInfo(EntryFormModel.NoteInvalid, new Dictionary<string, string>());
            }

            var ticked = Ticked.Count;
            if (ticked == 0)
            {
                errors[PlanField.Plans] = new ErrorInfo(PlansNone, new Dictionary<string, string>());
            }
            else if (ticked > PausePlansRequest.MaxLines)
            {
                errors[PlanField.Plans] = new ErrorInfo(PlansTooMany, new Dictionary<string, string> { ["max"] = PausePlansRequest.MaxLines.ToString(CultureInfo.InvariantCulture) });
            }

            return errors;
        }
    }

    /// <summary>Whether the form can be sent.</summary>
    public bool IsValid => Errors.Count == 0;

    /// <summary>Whether Confirm is available: no refusal is pending, or it is one a send again can get past (<see cref="BulkRefusal.CanSendAgain"/>).</summary>
    public bool CanConfirm => Refusal is null || Refusal.CanSendAgain;

    /// <summary>Whether "Pause plans" is worth offering for <paramref name="rows"/>: at least one plan has not ended.</summary>
    public static bool AnyPausable(IEnumerable<PlanRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Any(row => !row.IsEnded);
    }

    /// <summary>The request: the ticked plans with their pause IDs, the months, the mode, today and the note.</summary>
    /// <exception cref="InvalidOperationException">The form is not valid (a bug: the page sends only a valid form).</exception>
    public PausePlansRequest ToRequest() =>
        IsValid
            ? new PausePlansRequest(
                GroupId,
                From,
                Mode,
                Today,
                [.. Ticked.Select(item => new PausePlanLine(item.Row.Plan.Id, item.PauseId))],
                To,
                string.IsNullOrEmpty(Note) ? null : Note)
            : throw new InvalidOperationException("The form is not valid.");

    /// <summary>"Pause 1 plan" or "Pause 3 plans".</summary>
    public string SummaryTitle(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        var count = Ticked.Count;
        return count == 1 ? localizer["Plans.Bulk.Summary.Title.One"] : localizer["Plans.Bulk.Summary.Title.Other", count];
    }

    /// <summary>The months, what the mode does to each plan's end, the date and the note, as lines to show before anything is written.</summary>
    public IReadOnlyList<SummaryLine> Summary(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        var lines = new List<SummaryLine>
        {
            new("Plans.Summary.PauseFrom", MonthText.Format(From, culture)),
            new("Plans.Summary.PauseTo", To is { } last ? MonthText.Format(last, culture) : localizer["Plans.Summary.UntilChanged"].Value),
            new("Plans.Summary.PauseMode", localizer[Mode == PauseMode.Shift ? "Plans.Bulk.Mode.Shift" : "Plans.Bulk.Mode.Skip"].Value),
            new("Plans.Bulk.Summary.Date", Today.ToString("d", culture)),
        };
        if (!string.IsNullOrEmpty(Note))
        {
            lines.Add(new("Plans.Summary.Note", Note));
        }

        return lines;
    }

    /// <summary>"Not paused: &lt;plan&gt; (&lt;reason&gt;)" for every plan of the scope that is not ticked.</summary>
    public IReadOnlyList<string> NotPausedLines(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return [.. NotPaused.Select(item => localizer["Plans.Bulk.Summary.NotPaused", item.Row.Describe(localizer, culture), item.NotPausedReason(localizer)].Value)];
    }

    /// <summary>
    /// Sends the request. On success returns <c>true</c>; otherwise keeps the answer as <see cref="Refusal"/> and returns <c>false</c>:
    /// the form stays as it was, with the same IDs.
    /// </summary>
    public async Task<bool> SubmitAsync(PlansClient client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        var result = await client.PausePlansAsync(ToRequest(), cancellationToken).ConfigureAwait(false);
        Refusal = result.IsSuccess ? null : new BulkRefusal(ErrorInfo.From(result));
        return result.IsSuccess;
    }

    private bool InScope(BulkPauseCandidate candidate) => Scope is not { } bucketId || candidate.Row.Plan.BucketId == bucketId;

    private BulkPauseItem Evaluate(BulkPauseCandidate candidate)
    {
        var id = candidate.Row.Plan.Id;
        if (!pauseIds.TryGetValue(id, out var pauseId))
        {
            pauseId = Guid.CreateVersion7();
            pauseIds[id] = pauseId;
        }

        var reason = ReasonFor(candidate);
        return new BulkPauseItem(candidate.Row, pauseId, reason, reason is null && !unticked.Contains(id));
    }

    private PauseIneligibility? ReasonFor(BulkPauseCandidate candidate)
    {
        if (candidate.Row.Bucket is not { } bucket)
        {
            return PauseIneligibility.BucketUnknown;
        }

        if (bucket.Status == BucketStatus.Archived)
        {
            return PauseIneligibility.BucketArchived;
        }

        if (candidate.Row.IsEnded)
        {
            return PauseIneligibility.Ended;
        }

        return !MonthsInvalid && candidate.Pauses.Any(other => PlanPauseForm.Overlaps(other, From, To)) ? PauseIneligibility.Overlaps : null;
    }
}
