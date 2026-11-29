using System.Globalization;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Web.Api;
using FinTrack.Web.Entries;
using FinTrack.Web.Formatting;
using FinTrack.Web.Plans;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Buckets;

/// <summary>
/// The values of the "Set limit" dialog (plan 1b step 15, B12): one form sets, changes and removes a bucket's limit. The amount is
/// prefilled with the limit in force today (the Api's figure from the overview); a switch removes the limit, offered only while one
/// exists. The date is today and is not editable (a backdated limit would apply to deposits already made). The same limit as now, or
/// removing an absent one, is refused before sending (<c>input.limit_unchanged</c>); everything else the server judges.
/// </summary>
/// <remarks>One version 7 ID per form (invariant 13): every submit of the dialog sends it, so a double click writes once.</remarks>
public sealed class BucketLimitForm
{
    /// <summary>The name of the limit field, for its message.</summary>
    public const string LimitField = "limit";

    /// <summary>The name of the note field, for its message.</summary>
    public const string NoteField = PlanField.Note;

    /// <summary>The limit as typed is the one in force, or there is no limit to remove.</summary>
    public const string LimitUnchanged = "input.limit_unchanged";

    private readonly BucketSummaryDto summary;
    private readonly CultureInfo culture;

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
        LimitText = summary.Limit is { } current ? MoneyInput.Edit(current, culture) : null;
    }

    /// <summary>The bucket.</summary>
    public BucketDto Bucket { get; }

    /// <summary>The entry's client ID, fixed for the life of the form.</summary>
    public Guid Id { get; } = Guid.CreateVersion7();

    /// <summary>Today in the owner's time zone: the day the limit applies from.</summary>
    public DateOnly Today { get; }

    /// <summary>The limit in force today, or <c>null</c> for none.</summary>
    public Money? CurrentLimit => summary.Limit;

    /// <summary>Whether the "No limit" switch is offered: only while a limit exists.</summary>
    public bool CanRemove => CurrentLimit is not null;

    /// <summary>The limit as typed.</summary>
    public string? LimitText { get; set; }

    /// <summary>Whether the limit is removed (only with <see cref="CanRemove"/>).</summary>
    public bool NoLimit { get; set; }

    /// <summary>The optional note.</summary>
    public string? Note { get; set; }

    /// <summary>What is wrong, by field; empty when the form can be sent.</summary>
    public IReadOnlyDictionary<string, ErrorInfo> Errors => Check().Errors;

    /// <summary>Whether the form can be sent.</summary>
    public bool IsValid => Errors.Count == 0;

    /// <summary>Checks the form: every error by field, or the request.</summary>
    public PlanFormCheck<SetBucketLimitRequest> Check()
    {
        var errors = new Dictionary<string, ErrorInfo>(StringComparer.Ordinal);
        Money? limit = null;

        if (NoLimit)
        {
            if (CurrentLimit is null)
            {
                errors[LimitField] = Error(LimitUnchanged);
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
            else if (parsed.Value == CurrentLimit)
            {
                errors[LimitField] = Error(LimitUnchanged);
            }
            else
            {
                limit = parsed.Value;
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
        }

        return errors.Count == 0
            ? new PlanFormCheck<SetBucketLimitRequest>(errors, new SetBucketLimitRequest(Id, Today, limit, note))
            : new PlanFormCheck<SetBucketLimitRequest>(errors, null);
    }

    /// <summary>The request to send; every call builds the same one, with the same ID.</summary>
    /// <exception cref="InvalidOperationException">The form is not valid (a bug: the dialog sends only a valid form).</exception>
    public SetBucketLimitRequest ToRequest() => Check().Request ?? throw new InvalidOperationException("The form is not valid.");

    /// <summary>The lines of the summary shown before the write; only for a valid form.</summary>
    public IReadOnlyList<SummaryLine> Summary(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        var request = ToRequest();
        List<SummaryLine> lines =
        [
            new("Buckets.Limit.Summary.Bucket", BucketNames.Display(Bucket, localizer)),
            new("Buckets.Limit.Summary.Current", LimitOrNone(CurrentLimit, localizer)),
            new("Buckets.Limit.Summary.New", LimitOrNone(request.Limit, localizer)),
            new("Buckets.Limit.Summary.From", request.OccurredOn.ToString("d", culture)),
        ];

        if (request.Note is { } note)
        {
            lines.Add(new SummaryLine("Buckets.Limit.Summary.Note", note));
        }

        return lines;
    }

    /// <summary>
    /// A sentence under the summary when the new limit is at or below what the bucket already holds (B12 allows it): the goal counts as
    /// reached, its plans stop asking for money and new deposits are refused. <c>null</c> otherwise.
    /// </summary>
    public string? SummaryNote(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return ToRequest().Limit is { } limit && limit <= summary.NetContributed
            ? localizer["Buckets.Limit.AlreadyReached", MoneyFormatter.Format(summary.NetContributed, culture)].Value
            : null;
    }

    /// <summary>Sends the form's request; only for a valid form.</summary>
    public Task<ApiResult> SendAsync(BucketsClient client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.SetLimitAsync(Bucket.Id, ToRequest(), cancellationToken);
    }

    private string LimitOrNone(Money? limit, IStringLocalizer<SharedResource> localizer) =>
        limit is { } value ? MoneyFormatter.Format(value, culture) : localizer["Buckets.Limit.None"].Value;

    private static ErrorInfo Error(string code) => ErrorInfo.From(AppError.Validation(code));
}
