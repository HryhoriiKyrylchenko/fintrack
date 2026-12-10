using System.Globalization;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Formatting;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Plans;

/// <summary>One plan in the "Resume all" list: its pause that covers the current month, and what resuming it does.</summary>
/// <param name="Row">The plan with its bucket.</param>
/// <param name="Pause">The pause that covers the current month and can be resumed.</param>
/// <param name="EntryId">The ID of the entry that changes the pause; fixed for the life of the form.</param>
/// <param name="ResumeFrom">The first month the plan pays again.</param>
/// <param name="IsTicked">Whether the pause will be resumed.</param>
public sealed record BulkResumeItem(PlanRow Row, PlanPauseDto Pause, Guid EntryId, YearMonth ResumeFrom, bool IsTicked)
{
    /// <summary>The last paused month after the resume: the month before the first month to pay again.</summary>
    public YearMonth LastPausedMonth => ResumeFrom.Previous();
}

/// <summary>
/// The "Resume all" page (plan 2 step 11, C12): the pauses of the scope that cover the current month and can be resumed, all ticked,
/// ended together by one <c>ChangePlanPauses</c> group. Everything comes from the plans' list data: a line keeps its pause's first month
/// and mode and sets the last month to the month before <see cref="PlanPauses.DefaultResumeFrom"/>, as the list's single "Resume" does
/// (a pause that began earlier pays again from the current month; one that begins in the current month ends in it and pays again from
/// the next). The ticked plans are the owner's choice; no rule of the Web removes one.
/// </summary>
/// <remarks>The group ID and one entry ID per plan are made once and stay through every edit and every send (invariant 13).</remarks>
public sealed class BulkResumeForm
{
    private readonly CultureInfo culture;
    private readonly Dictionary<Guid, Guid> entryIds = [];
    private readonly HashSet<Guid> unticked = [];
    private readonly IReadOnlyList<PlanRow> rows;
    private Guid? scope;

    private BulkResumeForm(IReadOnlyList<PlanRow> rows, DateOnly today, CultureInfo culture, Guid? scope)
    {
        this.rows = rows;
        this.culture = culture;
        this.scope = scope;
        Today = today;
    }

    /// <summary>The group of the entries; made once per form.</summary>
    public Guid GroupId { get; } = Guid.CreateVersion7();

    /// <summary>Today in the owner's time zone: the entries' date.</summary>
    public DateOnly Today { get; }

    /// <summary>The month of <see cref="Today"/>.</summary>
    public YearMonth CurrentMonth => YearMonth.FromDate(Today);

    /// <summary>Every listed plan, for naming a refused one.</summary>
    public IReadOnlyList<PlanRow> Rows => rows;

    /// <summary>The refusal of the last send, or <c>null</c>; any change to the form clears it.</summary>
    public BulkRefusal? Refusal { get; private set; }

    /// <summary>The bucket whose plans are offered, or <c>null</c> for every plan.</summary>
    public Guid? Scope
    {
        get => scope;
        set
        {
            scope = value;
            Refusal = null;
        }
    }

    /// <summary>The pauses of the scope that can be resumed, in the order the plans are listed.</summary>
    public IReadOnlyList<BulkResumeItem> Items => [.. rows.Where(InScope).Select(Offer).OfType<BulkResumeItem>()];

    /// <summary>The pauses that will be resumed.</summary>
    public IReadOnlyList<BulkResumeItem> Ticked => [.. Items.Where(item => item.IsTicked)];

    /// <summary>A form over the listed plans <paramref name="rows"/>, offering those of the bucket <paramref name="scope"/> (every plan when <c>null</c>).</summary>
    public static BulkResumeForm Create(IReadOnlyList<PlanRow> rows, DateOnly today, CultureInfo culture, Guid? scope = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(culture);
        return new BulkResumeForm(rows, today, culture, scope);
    }

    /// <summary>Whether any of <paramref name="rows"/> has a pause that "Resume all" would offer: the Plans page shows the action only then.</summary>
    public static bool AnyResumable(IEnumerable<PlanRow> rows, YearMonth current)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Any(row => row.ResumablePause(current) is not null);
    }

    /// <summary>Ticks or unticks a plan.</summary>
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

    /// <summary>What is wrong, by field: no plan ticked, or more than one command takes.</summary>
    public IReadOnlyDictionary<string, ErrorInfo> Errors
    {
        get
        {
            var errors = new Dictionary<string, ErrorInfo>(StringComparer.Ordinal);
            var ticked = Ticked.Count;
            if (ticked == 0)
            {
                errors[PlanField.Plans] = new ErrorInfo(BulkPauseForm.PlansNone, new Dictionary<string, string>());
            }
            else if (ticked > ChangePlanPausesRequest.MaxLines)
            {
                errors[PlanField.Plans] = new ErrorInfo(
                    BulkPauseForm.PlansTooMany,
                    new Dictionary<string, string> { ["max"] = ChangePlanPausesRequest.MaxLines.ToString(CultureInfo.InvariantCulture) });
            }

            return errors;
        }
    }

    /// <summary>Whether the form can be sent.</summary>
    public bool IsValid => Errors.Count == 0;

    /// <summary>Whether Confirm is available: no refusal is pending, or it is one a send again can get past (<see cref="BulkRefusal.CanSendAgain"/>).</summary>
    public bool CanConfirm => Refusal is null || Refusal.CanSendAgain;

    /// <summary>The request: one line per ticked pause with its own first month and mode and the new last month.</summary>
    /// <exception cref="InvalidOperationException">The form is not valid (a bug: the page sends only a valid form).</exception>
    public ChangePlanPausesRequest ToRequest() =>
        IsValid
            ? new ChangePlanPausesRequest(
                GroupId,
                Today,
                [.. Ticked.Select(item => new PlanPauseChangeLine(item.EntryId, item.Row.Plan.Id, item.Pause.Id, item.Pause.From, item.Pause.Mode, item.LastPausedMonth))])
            : throw new InvalidOperationException("The form is not valid.");

    /// <summary>"Resume 1 plan" or "Resume 3 plans".</summary>
    public string SummaryTitle(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        var count = Ticked.Count;
        return count == 1 ? localizer["Plans.Bulk.Resume.Summary.Title.One"] : localizer["Plans.Bulk.Resume.Summary.Title.Other", count];
    }

    /// <summary>The second line of a plan: "&lt;its pause now&gt;. Pays again from &lt;month&gt;." (the first is <see cref="PlanRow.ShortLine"/>).</summary>
    public string DetailLine(BulkResumeItem item, IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer["Plans.Bulk.Resume.Detail", PlanPauses.Describe(item.Pause, localizer, culture), MonthText.Format(item.ResumeFrom, culture)];
    }

    /// <summary>
    /// Sends the request. On success returns <c>true</c>; otherwise keeps the answer as <see cref="Refusal"/> and returns <c>false</c>:
    /// the form stays as it was, with the same IDs.
    /// </summary>
    public async Task<bool> SubmitAsync(PlansClient client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        var result = await client.ChangePausesAsync(ToRequest(), cancellationToken).ConfigureAwait(false);
        Refusal = result.IsSuccess ? null : new BulkRefusal(ErrorInfo.From(result));
        return result.IsSuccess;
    }

    private bool InScope(PlanRow row) => Scope is not { } bucketId || row.Plan.BucketId == bucketId;

    private BulkResumeItem? Offer(PlanRow row)
    {
        if (row.ResumablePause(CurrentMonth) is not { } pause)
        {
            return null;
        }

        var id = row.Plan.Id;
        if (!entryIds.TryGetValue(id, out var entryId))
        {
            entryId = Guid.CreateVersion7();
            entryIds[id] = entryId;
        }

        return new BulkResumeItem(row, pause, entryId, PlanPauses.DefaultResumeFrom(pause, CurrentMonth), !unticked.Contains(id));
    }
}
