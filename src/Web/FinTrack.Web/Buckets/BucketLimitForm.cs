using System.Globalization;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Api;
using FinTrack.Web.Entries;
using FinTrack.Web.Formatting;
using FinTrack.Web.Plans;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Buckets;

/// <summary>What one confirmation of the dialog writes: the limit first, then the goal date; a part that did not change is <c>null</c>.</summary>
/// <param name="Limit">The limit request, or <c>null</c> when the limit stays.</param>
/// <param name="Goal">The goal request, or <c>null</c> when the goal date stays.</param>
public sealed record BucketLimitChanges(SetBucketLimitRequest? Limit, SetBucketGoalRequest? Goal);

/// <summary>
/// The values of the "Set limit" dialog (plan 1b step 15, B12; plan 2 step 26, C16): one form sets, changes and removes a bucket's limit
/// and sets or clears its goal date. The amount is prefilled with the limit in force today (the Api's figure from the overview); a switch
/// removes the limit, offered only while one exists. The limit's date is today and is not editable (a backdated limit would apply to
/// deposits already made). Only what changed is sent, the limit first, because a goal needs a limit in force. Nothing changed is refused
/// before sending (<c>input.limit_unchanged</c>), and so is a note without a limit change (the note belongs to the limit's entry) and a
/// newly chosen month that has passed; everything else the server judges.
/// </summary>
/// <remarks>
/// One version 7 ID per limit write (invariant 13): every submit sends it, so a double click writes once. When the limit is saved and the
/// goal fails, the form starts over from the saved limit with a new ID and no note, so a retry sends only the goal. After a lost
/// answer the stored value is unknown until a write of it succeeds: the limit or the goal is then sent even when changed back.
/// </remarks>
public sealed class BucketLimitForm
{
    /// <summary>The name of the limit field, for its message.</summary>
    public const string LimitField = "limit";

    /// <summary>The name of the goal date field, for its message.</summary>
    public const string GoalField = "goal";

    /// <summary>The name of the note field, for its message.</summary>
    public const string NoteField = PlanField.Note;

    /// <summary>Neither the limit nor the goal date would change.</summary>
    public const string LimitUnchanged = "input.limit_unchanged";

    /// <summary>A note was typed, but there is no limit change to save it with.</summary>
    public const string NoteWithoutLimit = "input.note_without_limit";

    private const string GoalMonthPast = "goal.month_past";
    private const string GoalLimitRequired = "goal.limit_required";

    private readonly BucketSummaryDto summary;
    private readonly CultureInfo culture;
    private YearMonth? storedGoal;

    // After a call whose answer was lost the stored value is unknown, so the chosen one is sent even when it was changed back. Only a
    // successful write clears it: a later refusal does not show what the lost write did.
    private bool limitUnknown;
    private bool goalUnknown;

    /// <summary>A form for <paramref name="bucket"/>, whose figures from the overview are <paramref name="summary"/>.</summary>
    public BucketLimitForm(BucketDto bucket, BucketSummaryDto summary, DateOnly today, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(bucket);
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(culture);

        Bucket = bucket;
        this.summary = summary;
        this.culture = culture;
        Today = today;
        CurrentLimit = summary.Limit;
        LimitText = summary.Limit is { } current ? MoneyInput.Edit(current, culture) : null;
        storedGoal = summary.Goal?.TargetMonth;
        GoalMonth = storedGoal;
    }

    /// <summary>The bucket.</summary>
    public BucketDto Bucket { get; }

    /// <summary>The limit entry's client ID; a new one only after a limit was saved.</summary>
    public Guid Id { get; private set; } = Guid.CreateVersion7();

    /// <summary>Today in the owner's time zone: the day the limit applies from.</summary>
    public DateOnly Today { get; }

    /// <summary>The owner's current month: the earliest a goal date can be newly set to.</summary>
    public YearMonth CurrentMonth => YearMonth.FromDate(Today);

    /// <summary>The limit in force today, or <c>null</c> for none; after this form saved a limit, that one.</summary>
    public Money? CurrentLimit { get; private set; }

    /// <summary>Whether the "No limit" switch is offered: while a limit exists, or may exist after a lost answer.</summary>
    public bool CanRemove => CurrentLimit is not null || limitUnknown;

    /// <summary>The limit as typed.</summary>
    public string? LimitText { get; set; }

    /// <summary>Whether the limit is removed (only with <see cref="CanRemove"/>).</summary>
    public bool NoLimit { get; set; }

    /// <summary>The goal date, or <c>null</c> for none; not sent while <see cref="NoLimit"/> (the stored one is kept).</summary>
    public YearMonth? GoalMonth { get; set; }

    /// <summary>The month the field starts at when a goal date is switched on: the stored one, else the current month.</summary>
    public YearMonth DefaultGoalMonth => storedGoal ?? CurrentMonth;

    /// <summary>The optional note of the limit change.</summary>
    public string? Note { get; set; }

    /// <summary>Whether a write was sent, so the page may be out of date even when the dialog is cancelled.</summary>
    public bool SentAnything { get; private set; }

    /// <summary>Whether the last read limit may be out of date, because the answer to a limit write was lost: the summary says so.</summary>
    public bool LimitMayDiffer => limitUnknown;

    /// <summary>Whether the limit was saved and then the goal date failed: the dialog tells the owner so.</summary>
    public bool LimitSavedWithoutGoal { get; private set; }

    /// <summary>
    /// The resource key of what the dialog says about a goal date that failed: it is not saved although the limit is, or, after a lost
    /// answer, this is not known and whether it is sent again (a month that has passed is not). <c>null</c> when there is nothing to say,
    /// and after a lost answer while <see cref="NoLimit"/>: then <see cref="SummaryNote"/> says it.
    /// </summary>
    public string? GoalFailureKey => (goalUnknown, LimitSavedWithoutGoal) switch
    {
        (true, _) when NoLimit => null,
        (true, _) when GoalPassed => "Buckets.Limit.GoalUnknownPassed",
        (true, true) => "Buckets.Limit.GoalUnknown",
        (false, true) => "Buckets.Limit.GoalNotSaved",
        _ => null,
    };

    private bool GoalPassed => GoalMonth is { } month && month < CurrentMonth;

    /// <summary>What is wrong, by field; empty when the form can be sent.</summary>
    public IReadOnlyDictionary<string, ErrorInfo> Errors => Check().Errors;

    /// <summary>Whether the form can be sent.</summary>
    public bool IsValid => Errors.Count == 0;

    /// <summary>
    /// Whether the summary offers to confirm again after the failure <paramref name="errorCode"/>: after a partial success (only the goal
    /// is sent then), and when the answer was lost (the same ID and body are sent).
    /// </summary>
    public bool CanRetry(string errorCode) => LimitSavedWithoutGoal || ApiClient.IsAnswerLost(errorCode);

    /// <summary>Checks the form: every error by field, or the requests.</summary>
    public PlanFormCheck<BucketLimitChanges> Check()
    {
        var errors = new Dictionary<string, ErrorInfo>(StringComparer.Ordinal);
        var passed = GoalPassed;
        var goalChanged = !NoLimit && (GoalMonth != storedGoal || (goalUnknown && !passed));
        var limitChanged = false;
        Money? limit = null;

        if (goalChanged && passed)
        {
            errors[GoalField] = Error(GoalMonthPast);
        }

        if (NoLimit)
        {
            limitChanged = CanRemove;
            if (!limitChanged)
            {
                errors[LimitField] = Error(LimitUnchanged);
            }
        }
        else if (!CanRemove && string.IsNullOrWhiteSpace(LimitText) && goalChanged)
        {
            // Without any limit a goal date can only be cleared.
            if (GoalMonth is not null && !passed)
            {
                errors[GoalField] = Error(GoalLimitRequired);
            }
        }
        else
        {
            var parsed = MoneyInput.Parse(LimitText, Bucket.Currency, culture);
            if (parsed.IsFailed)
            {
                errors[LimitField] = ErrorInfo.From(parsed.Errors[0]);
            }
            else if (parsed.Value.Amount <= 0m)
            {
                errors[LimitField] = Error(ErrorCodes.MoneyAmountNotPositive);
            }
            else if (parsed.Value != CurrentLimit || limitUnknown)
            {
                limit = parsed.Value;
                limitChanged = true;
            }
        }

        string? note = null;
        if (!string.IsNullOrEmpty(Note))
        {
            note = Note;
            if (!EntryFormModel.IsValidNote(Note))
            {
                errors[NoteField] = Error(EntryFormModel.NoteInvalid);
            }
            else if (!limitChanged && !errors.ContainsKey(LimitField))
            {
                errors[NoteField] = Error(NoteWithoutLimit);
            }
        }

        if (errors.Count == 0 && !limitChanged && !goalChanged)
        {
            errors[LimitField] = Error(LimitUnchanged);
        }

        return errors.Count == 0
            ? new PlanFormCheck<BucketLimitChanges>(errors, new BucketLimitChanges(
                limitChanged ? new SetBucketLimitRequest(Id, Today, limit, note) : null,
                goalChanged ? new SetBucketGoalRequest(GoalMonth) : null))
            : new PlanFormCheck<BucketLimitChanges>(errors, null);
    }

    /// <summary>What to send; until something is saved, every call builds the same requests, with the same ID.</summary>
    /// <exception cref="InvalidOperationException">The form is not valid (a bug: the dialog sends only a valid form).</exception>
    public BucketLimitChanges ToRequest() => Check().Request ?? throw new InvalidOperationException("The form is not valid.");

    /// <summary>The lines of the summary shown before the write, only about what will be sent; only for a valid form.</summary>
    public IReadOnlyList<SummaryLine> Summary(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        var changes = ToRequest();
        List<SummaryLine> lines = [new("Buckets.Limit.Summary.Bucket", BucketNames.Display(Bucket, localizer))];

        if (changes.Limit is { } limit)
        {
            lines.Add(new SummaryLine("Buckets.Limit.Summary.Current", LimitOrNone(CurrentLimit, localizer)));
            lines.Add(new SummaryLine("Buckets.Limit.Summary.New", LimitOrNone(limit.Limit, localizer)));
            lines.Add(new SummaryLine("Buckets.Limit.Summary.From", limit.OccurredOn.ToString("d", culture)));
            if (limit.Note is { } note)
            {
                lines.Add(new SummaryLine("Buckets.Limit.Summary.Note", note));
            }
        }

        if (changes.Goal is { } goal)
        {
            lines.Add(new SummaryLine("Buckets.Limit.Summary.GoalCurrent", MonthOrNone(storedGoal, localizer)));
            lines.Add(new SummaryLine("Buckets.Limit.Summary.GoalNew", MonthOrNone(goal.TargetMonth, localizer)));
        }

        return lines;
    }

    /// <summary>
    /// A sentence under the summary: when the new limit is at or below what the bucket already holds (B12 allows it), that the goal counts
    /// as reached, its plans stop asking for money and new deposits are refused; when the limit is removed, that a changed goal date is
    /// not saved, and that a stored one is kept (after a lost answer, that it is not known which). <c>null</c> otherwise.
    /// </summary>
    public string? SummaryNote(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        if (ToRequest().Limit is not { } request)
        {
            return null;
        }

        if (request.Limit is { } limit)
        {
            return limit <= summary.NetContributed
                ? localizer["Buckets.Limit.AlreadyReached", MoneyFormatter.Format(summary.NetContributed, culture)].Value
                : null;
        }

        if (goalUnknown)
        {
            return localizer["Buckets.Limit.GoalUnknownKept"].Value;
        }

        var dropped = GoalMonth != storedGoal;
        if (storedGoal is { } month)
        {
            return localizer[dropped ? "Buckets.Limit.GoalNotSentKept" : "Buckets.Limit.GoalKept", MonthText.Format(month, culture)].Value;
        }

        return dropped ? localizer["Buckets.Limit.GoalNotSent"].Value : null;
    }

    /// <summary>
    /// Sends what changed, only for a valid form: the limit, then the goal date. A failed limit sends no goal. A failed goal after a saved
    /// limit leaves the form at the saved limit, so another send has only the goal.
    /// </summary>
    public async Task<ApiResult> SendAsync(BucketsClient client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        var changes = ToRequest();
        SetBucketLimitRequest? savedLimit = null;
        SentAnything = true;

        if (changes.Limit is { } limit)
        {
            LimitSavedWithoutGoal = false;
            var saved = await client.SetLimitAsync(Bucket.Id, limit, cancellationToken).ConfigureAwait(false);
            if (!saved.IsSuccess)
            {
                limitUnknown |= ApiClient.IsAnswerLost(saved.ErrorCode);
                return saved;
            }

            limitUnknown = false;
            savedLimit = limit;
        }

        if (changes.Goal is { } goal)
        {
            var set = await client.SetGoalAsync(Bucket.Id, goal, cancellationToken).ConfigureAwait(false);
            if (!set.IsSuccess)
            {
                goalUnknown |= ApiClient.IsAnswerLost(set.ErrorCode);
                if (savedLimit is not null)
                {
                    StartFrom(savedLimit.Limit);
                    LimitSavedWithoutGoal = true;
                }

                return set;
            }

            storedGoal = goal.TargetMonth;
            goalUnknown = false;
        }

        LimitSavedWithoutGoal = false;
        return ApiResult.Success;
    }

    // The saved limit is the one in force now: another change is another entry (the old ID with another amount would be refused), and the
    // note was saved with this one.
    private void StartFrom(Money? saved)
    {
        CurrentLimit = saved;
        LimitText = saved is { } value ? MoneyInput.Edit(value, culture) : null;
        NoLimit = false;
        Note = null;
        Id = Guid.CreateVersion7();
    }

    private string LimitOrNone(Money? limit, IStringLocalizer<SharedResource> localizer) =>
        limit is { } value ? MoneyFormatter.Format(value, culture) : localizer["Buckets.Limit.None"].Value;

    private string MonthOrNone(YearMonth? month, IStringLocalizer<SharedResource> localizer) =>
        month is { } value ? MonthText.Format(value, culture) : localizer["Buckets.Limit.NoGoal"].Value;

    private static ErrorInfo Error(string code) => ErrorInfo.From(AppError.Validation(code));
}
