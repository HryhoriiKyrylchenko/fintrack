using System.Globalization;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Api;
using FinTrack.Web.Formatting;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Plans;

/// <summary>What the pause dialog does.</summary>
public enum PlanPauseKind
{
    /// <summary>A new pause.</summary>
    New,

    /// <summary>New months or mode for an existing pause.</summary>
    Change,

    /// <summary>Resume: the pause ends the month before the first month to pay again.</summary>
    Resume,
}

/// <summary>
/// The values of the pause dialog (plan 1b step 14): a new pause, a change of one, or a resume, which is a change that sets the
/// pause's last month. Defaults: a new pause from the current month, until changed, mode <see cref="PauseMode.Shift"/>; a resume
/// pays again from the current month when the pause began earlier, otherwise from the month after its start. The pause's months
/// may not share a month with another pause of the plan (<c>plan.pause_overlaps</c>; a change never overlaps itself) and its last
/// month may not precede its first (<c>plan.months_invalid</c>). A pause that would change a month already past is the server's to
/// refuse (<c>plan.past_period_changed</c>).
/// </summary>
public sealed class PlanPauseForm : PlanForm
{
    private readonly PlanRow row;
    private readonly IReadOnlyList<PlanPauseDto> pauses;
    private readonly Guid? pauseId;

    private PlanPauseForm(PlanRow row, IReadOnlyList<PlanPauseDto> pauses, PlanPauseKind kind, PlanPauseDto? pause, DateOnly today, CultureInfo culture)
        : base(today, culture)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(pauses);
        this.row = row;
        this.pauses = pauses;
        Kind = kind;
        pauseId = pause?.Id;
        From = pause?.From ?? CurrentMonth;
        To = pause?.To;
        Mode = pause?.Mode ?? PauseMode.Shift;
        if (kind == PlanPauseKind.Resume)
        {
            ResumeFrom = PlanPauses.DefaultResumeFrom(pause!, CurrentMonth);
        }
    }

    /// <summary>What the dialog does.</summary>
    public PlanPauseKind Kind { get; }

    /// <summary>The plan.</summary>
    public PlanRow Row => row;

    /// <summary>The first paused month.</summary>
    public YearMonth From { get; set; }

    /// <summary>The last paused month, or <c>null</c> to pause until changed.</summary>
    public YearMonth? To { get; set; }

    /// <summary>Whether paused months move the plan's end later or are dropped.</summary>
    public PauseMode Mode { get; set; }

    /// <summary>For a resume, the first month to pay again.</summary>
    public YearMonth ResumeFrom { get; set; }

    /// <summary>A form for a new pause of <paramref name="row"/>, whose other pauses are <paramref name="pauses"/>.</summary>
    public static PlanPauseForm ForNew(PlanRow row, IReadOnlyList<PlanPauseDto> pauses, DateOnly today, CultureInfo culture) =>
        new(row, pauses, PlanPauseKind.New, pause: null, today, culture);

    /// <summary>A form that changes <paramref name="pause"/>, one of <paramref name="pauses"/>, starting from its values.</summary>
    public static PlanPauseForm ForChange(PlanRow row, PlanPauseDto pause, IReadOnlyList<PlanPauseDto> pauses, DateOnly today, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(pause);
        return new(row, pauses, PlanPauseKind.Change, pause, today, culture);
    }

    /// <summary>A form that resumes <paramref name="pause"/>, one of <paramref name="pauses"/>.</summary>
    public static PlanPauseForm ForResume(PlanRow row, PlanPauseDto pause, IReadOnlyList<PlanPauseDto> pauses, DateOnly today, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(pause);
        return new(row, pauses, PlanPauseKind.Resume, pause, today, culture);
    }

    /// <inheritdoc />
    public override IReadOnlyDictionary<string, ErrorInfo> Errors => Build().Errors;

    /// <summary>The last paused month the form sends: the month before <see cref="ResumeFrom"/> for a resume.</summary>
    public YearMonth? LastPausedMonth => Kind == PlanPauseKind.Resume ? ResumeFrom.Previous() : To;

    /// <summary>The request of a new pause.</summary>
    /// <exception cref="InvalidOperationException">The form is not a valid new pause (a bug: the dialog sends only a valid form).</exception>
    public PausePlanRequest ToPauseRequest()
    {
        var (errors, to, note) = Build();
        return Kind == PlanPauseKind.New && errors.Count == 0
            ? new PausePlanRequest(Id, From, Mode, Today, to, note)
            : throw new InvalidOperationException("The form is not a valid new pause.");
    }

    /// <summary>The request that changes or resumes a pause.</summary>
    /// <exception cref="InvalidOperationException">The form is not a valid change or resume (a bug: the dialog sends only a valid form).</exception>
    public ChangePlanPauseRequest ToChangeRequest()
    {
        var (errors, to, note) = Build();
        return Kind != PlanPauseKind.New && errors.Count == 0
            ? new ChangePlanPauseRequest(Id, From, Mode, Today, to, note)
            : throw new InvalidOperationException("The form is not a valid change of a pause.");
    }

    /// <inheritdoc />
    public override IReadOnlyList<SummaryLine> Summary(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        var (errors, to, note) = Build();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException("The form is not valid.");
        }

        var lines = new List<SummaryLine> { new("Plans.Summary.Plan", row.Describe(localizer, Culture)) };
        if (Kind == PlanPauseKind.Resume)
        {
            lines.Add(new("Plans.Summary.PauseNow", PlanPauses.Describe(new PlanPauseDto(pauseId!.Value, From, To, Mode), localizer, Culture)));
            lines.Add(new("Plans.Summary.ResumeFrom", MonthText.Format(ResumeFrom, Culture)));
        }
        else
        {
            lines.Add(new("Plans.Summary.PauseFrom", MonthText.Format(From, Culture)));
            lines.Add(new("Plans.Summary.PauseTo", to is { } last ? MonthText.Format(last, Culture) : localizer["Plans.Summary.UntilChanged"].Value));
            lines.Add(new("Plans.Summary.PauseMode", localizer[Mode == PauseMode.Shift ? "Plans.PauseMode.Shift" : "Plans.PauseMode.Skip"].Value));
        }

        if (note is not null)
        {
            lines.Add(new("Plans.Summary.Note", note));
        }

        return lines;
    }

    /// <inheritdoc />
    public override Task<ApiResult> SendAsync(PlansClient client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return Kind == PlanPauseKind.New
            ? client.PauseAsync(row.Plan.Id, ToPauseRequest(), cancellationToken)
            : client.ChangePauseAsync(row.Plan.Id, pauseId!.Value, ToChangeRequest(), cancellationToken);
    }

    private (Dictionary<string, ErrorInfo> Errors, YearMonth? To, string? Note) Build()
    {
        var errors = new Dictionary<string, ErrorInfo>(StringComparer.Ordinal);
        var field = Kind == PlanPauseKind.Resume ? PlanField.ResumeFrom : PlanField.To;

        // A resume's last paused month is the month before the one to pay again, which must leave at least the pause's first month.
        var monthsInvalid = Kind == PlanPauseKind.Resume ? ResumeFrom <= From : To < From;
        if (monthsInvalid)
        {
            errors[field] = Error(PlanCodes.MonthsInvalid);
        }

        var to = monthsInvalid ? To : LastPausedMonth;
        if (!monthsInvalid && Kind == PlanPauseKind.Resume && to == To)
        {
            errors[field] = Error(PlanCodes.ResumeUnchanged);
        }

        if (!monthsInvalid && !errors.ContainsKey(field) && pauses.Any(other => other.Id != pauseId && Overlaps(other, From, to)))
        {
            errors[field] = Error(PlanCodes.PauseOverlaps);
        }

        var note = CheckedNote(errors, required: false);
        return (errors, to, note);
    }

    // Two month ranges share a month; a missing end lasts forever.
    internal static bool Overlaps(PlanPauseDto other, YearMonth from, YearMonth? to) =>
        (to is null || other.From <= to) && (other.To is null || other.To >= from);
}
