using System.Globalization;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Api;
using FinTrack.Web.Entries;
using FinTrack.Web.Formatting;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Plans;

/// <summary>The names of the plan forms' fields, for their messages.</summary>
public static class PlanField
{
    /// <summary>The bucket of a new plan.</summary>
    public const string Bucket = "bucket";

    /// <summary>The monthly amount, or the amount waived.</summary>
    public const string Amount = "amount";

    /// <summary>The first month.</summary>
    public const string From = "from";

    /// <summary>The last month.</summary>
    public const string To = "to";

    /// <summary>The first month to pay again after a pause.</summary>
    public const string ResumeFrom = "resumeFrom";

    /// <summary>The note, or the reason of a waiver.</summary>
    public const string Note = "note";

    /// <summary>The ticked plans of a bulk pause or resume.</summary>
    public const string Plans = "plans";
}

/// <summary>The server's codes the plan forms check before sending (the Api still judges everything).</summary>
public static class PlanCodes
{
    /// <summary>An end before the start, a pause's last month before its first, or a month outside the plan's months.</summary>
    public const string MonthsInvalid = "plan.months_invalid";

    /// <summary>The pause shares a month with another pause of the plan.</summary>
    public const string PauseOverlaps = "plan.pause_overlaps";

    /// <summary>A waiver above the plan's shortfall.</summary>
    public const string WaiverExceedsShortfall = "plan.waiver_exceeds_shortfall";

    /// <summary>A resume that would not change the pause: it already ends in the month before the first month to pay again.</summary>
    public const string ResumeUnchanged = "input.resume_unchanged";
}

/// <summary>One line of a form's summary: a resource key for the label and the value as text.</summary>
/// <param name="LabelKey">The resource key of the label.</param>
/// <param name="Value">The value, already formatted.</param>
public sealed record SummaryLine(string LabelKey, string Value);

/// <summary>What checking a form gives: every error by field, or the request to send.</summary>
/// <typeparam name="TRequest">The Api request the form builds.</typeparam>
/// <param name="Errors">The errors by field; empty when the request is there.</param>
/// <param name="Request">The request, or <c>null</c> when something is wrong.</param>
public sealed record PlanFormCheck<TRequest>(IReadOnlyDictionary<string, ErrorInfo> Errors, TRequest? Request)
    where TRequest : class;

/// <summary>
/// What the five plan dialogs share (plan 1b step 14): one version 7 ID fixed when the form opens, so a double click or a retry
/// after a lost answer writes once (invariant 13); "today" for the owner and the current month from it; checks that use the
/// server's codes where they exist and <c>input.*</c> codes otherwise; a summary to show before anything is written (DESIGN 1.6);
/// and the call that sends it. The entry's date is today and is not editable.
/// </summary>
public abstract class PlanForm
{
    private readonly CultureInfo culture;

    /// <summary>A form for a day in the owner's time zone, reading typed amounts in <paramref name="culture"/>.</summary>
    protected PlanForm(DateOnly today, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        Today = today;
        this.culture = culture;
        CurrentMonth = YearMonth.FromDate(today);
    }

    /// <summary>The entry's client ID, fixed for the life of the form.</summary>
    public Guid Id { get; } = Guid.CreateVersion7();

    /// <summary>Today in the owner's time zone: the entry's date.</summary>
    public DateOnly Today { get; }

    /// <summary>The month of <see cref="Today"/>.</summary>
    public YearMonth CurrentMonth { get; }

    /// <summary>The optional note (the reason of a waiver, which is required).</summary>
    public string? Note { get; set; }

    /// <summary>The culture amounts are typed and shown in.</summary>
    protected CultureInfo Culture => culture;

    /// <summary>What is wrong, by field; empty when the form can be sent.</summary>
    public abstract IReadOnlyDictionary<string, ErrorInfo> Errors { get; }

    /// <summary>Whether the form can be sent.</summary>
    public bool IsValid => Errors.Count == 0;

    /// <summary>The lines of the summary shown before the write; only for a valid form.</summary>
    public abstract IReadOnlyList<SummaryLine> Summary(IStringLocalizer<SharedResource> localizer);

    /// <summary>A line that replaces the summary's introduction, for example a question naming the plan and the amount; <c>null</c> for none.</summary>
    public virtual string? SummaryTitle(IStringLocalizer<SharedResource> localizer) => null;

    /// <summary>A sentence under the summary, for example that no money moves; <c>null</c> for none.</summary>
    public virtual string? SummaryNote(IStringLocalizer<SharedResource> localizer) => null;

    /// <summary>Sends the form's request; only for a valid form.</summary>
    public abstract Task<ApiResult> SendAsync(PlansClient client, CancellationToken cancellationToken);

    /// <summary>An error with a code and no parameters.</summary>
    protected static ErrorInfo Error(string code) => ErrorInfo.From(AppError.Validation(code));

    /// <summary>The note as the request carries it: <c>null</c> when empty; a note the server would refuse (or a missing required one) is an error.</summary>
    protected string? CheckedNote(Dictionary<string, ErrorInfo> errors, bool required)
    {
        if (string.IsNullOrEmpty(Note))
        {
            if (required)
            {
                errors[PlanField.Note] = Error(EntryFormModel.ReasonRequired);
            }

            return null;
        }

        if (!EntryFormModel.IsValidNote(Note))
        {
            errors[PlanField.Note] = Error(EntryFormModel.NoteInvalid);
        }

        return Note;
    }

    /// <summary>An amount in <paramref name="currency"/> above zero, read strictly; otherwise its error at <see cref="PlanField.Amount"/>.</summary>
    protected Money? PositiveAmount(string? text, Currency currency, Dictionary<string, ErrorInfo> errors)
    {
        var parsed = MoneyInput.Parse(text, currency, culture);
        if (parsed.IsFailed)
        {
            errors[PlanField.Amount] = ErrorInfo.From(parsed.Errors[0]);
            return null;
        }

        if (parsed.Value.Amount <= 0m)
        {
            errors[PlanField.Amount] = Error(ErrorCodes.MoneyAmountNotPositive);
            return null;
        }

        return parsed.Value;
    }

    /// <summary>A month, or "No end" for <c>null</c>.</summary>
    protected string MonthOrNoEnd(YearMonth? month, IStringLocalizer<SharedResource> localizer) =>
        month is { } value ? MonthText.Format(value, culture) : localizer["Plans.Summary.NoEnd"].Value;
}

/// <summary>A plan form that builds one kind of request.</summary>
/// <typeparam name="TRequest">The Api request.</typeparam>
public abstract class PlanForm<TRequest>(DateOnly today, CultureInfo culture) : PlanForm(today, culture)
    where TRequest : class
{
    /// <inheritdoc />
    public sealed override IReadOnlyDictionary<string, ErrorInfo> Errors => Check().Errors;

    /// <summary>Checks the form: every error by field, or the request.</summary>
    public abstract PlanFormCheck<TRequest> Check();

    /// <summary>The request to send; every call builds the same one, with the same ID.</summary>
    /// <exception cref="InvalidOperationException">The form is not valid (a bug: the dialog sends only a valid form).</exception>
    public TRequest ToRequest() => Check().Request ?? throw new InvalidOperationException("The form is not valid.");

    /// <inheritdoc />
    public sealed override IReadOnlyList<SummaryLine> Summary(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return Summary(ToRequest(), localizer);
    }

    /// <inheritdoc />
    public sealed override Task<ApiResult> SendAsync(PlansClient client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return Send(client, ToRequest(), cancellationToken);
    }

    /// <summary>The summary lines for a valid request.</summary>
    protected abstract IReadOnlyList<SummaryLine> Summary(TRequest request, IStringLocalizer<SharedResource> localizer);

    /// <summary>Sends a valid request.</summary>
    protected abstract Task<ApiResult> Send(PlansClient client, TRequest request, CancellationToken cancellationToken);

    /// <summary>The note line, when there is a note.</summary>
    protected static IEnumerable<SummaryLine> NoteLines(string? note, string labelKey) =>
        note is null ? [] : [new SummaryLine(labelKey, note)];
}
