using System.Globalization;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Api;
using FinTrack.Web.Buckets;
using FinTrack.Web.Entries;
using FinTrack.Web.Formatting;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Plans;

/// <summary>
/// The values of the "Create a plan" dialog (plan 1b step 14): a bucket, a monthly amount in its currency, a first month and an
/// optional last month. Defaults: the current month, no end. A plan may start in the past (catching up) or later; the server
/// judges everything else.
/// </summary>
public sealed class CreatePlanForm(DateOnly today, CultureInfo culture) : PlanForm<CreatePlanRequest>(today, culture)
{
    /// <summary>The bucket the plan saves into.</summary>
    public BucketDto? Bucket { get; set; }

    /// <summary>The monthly amount as typed.</summary>
    public string? AmountText { get; set; }

    /// <summary>The first month that accrues.</summary>
    public YearMonth From { get; set; } = YearMonth.FromDate(today);

    /// <summary>The last month that accrues, or <c>null</c> for no end.</summary>
    public YearMonth? To { get; set; }

    /// <summary>The buckets a plan can save into: the owner's active ones, never the system bucket.</summary>
    public static IReadOnlyList<BucketDto> Offered(IReadOnlyList<BucketDto> buckets)
    {
        ArgumentNullException.ThrowIfNull(buckets);
        return [.. buckets.Where(bucket => bucket.Status == BucketStatus.Active && bucket.SystemRole == BucketSystemRole.None)];
    }

    /// <inheritdoc />
    public override PlanFormCheck<CreatePlanRequest> Check()
    {
        var errors = new Dictionary<string, ErrorInfo>(StringComparer.Ordinal);
        Money? amount = null;
        if (Bucket is null)
        {
            errors[PlanField.Bucket] = Error(EntryFormModel.TargetRequired);
        }
        else
        {
            amount = PositiveAmount(AmountText, Bucket.Currency, errors);
        }

        if (To < From)
        {
            errors[PlanField.To] = Error(PlanCodes.MonthsInvalid);
        }

        var note = CheckedNote(errors, required: false);
        return errors.Count == 0 && Bucket is { } bucket && amount is { } money
            ? new PlanFormCheck<CreatePlanRequest>(errors, new CreatePlanRequest(Id, bucket.Id, money, From, Today, To, note))
            : new PlanFormCheck<CreatePlanRequest>(errors, null);
    }

    /// <inheritdoc />
    protected override IReadOnlyList<SummaryLine> Summary(CreatePlanRequest request, IStringLocalizer<SharedResource> localizer) =>
    [
        new("Plans.Summary.Bucket", BucketNames.Display(Bucket!, localizer)),
        new("Plans.Summary.Amount", MoneyFormatter.Format(request.Amount, Culture)),
        new("Plans.Summary.From", MonthText.Format(request.ValidFrom, Culture)),
        new("Plans.Summary.To", MonthOrNoEnd(request.ValidTo, localizer)),
        .. NoteLines(request.Note, "Plans.Summary.Note"),
    ];

    /// <inheritdoc />
    protected override Task<ApiResult> Send(PlansClient client, CreatePlanRequest request, CancellationToken cancellationToken) =>
        client.CreateAsync(request, cancellationToken);
}
