using System.Globalization;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Api;
using FinTrack.Web.Formatting;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Plans;

/// <summary>
/// The values of the "Change the amount" dialog (plan 1b step 14): a new monthly amount in the plan's currency from a month on
/// (a new version). The default month is the current one, or the plan's first month when it starts later. The month must be
/// within the plan's months (<c>plan.months_invalid</c>); a month that would change one already past is the server's to refuse
/// (<c>plan.past_period_changed</c>).
/// </summary>
public sealed class ChangePlanAmountForm : PlanForm<ChangePlanAmountRequest>
{
    private readonly PlanRow row;

    /// <summary>A form for <paramref name="row"/>.</summary>
    public ChangePlanAmountForm(PlanRow row, DateOnly today, CultureInfo culture)
        : base(today, culture)
    {
        ArgumentNullException.ThrowIfNull(row);
        this.row = row;
        From = row.Plan.ValidFrom > CurrentMonth ? row.Plan.ValidFrom : CurrentMonth;
    }

    /// <summary>The plan.</summary>
    public PlanRow Row => row;

    /// <summary>The new monthly amount as typed.</summary>
    public string? AmountText { get; set; }

    /// <summary>The first month of the new amount.</summary>
    public YearMonth From { get; set; }

    /// <inheritdoc />
    public override PlanFormCheck<ChangePlanAmountRequest> Check()
    {
        var errors = new Dictionary<string, ErrorInfo>(StringComparer.Ordinal);
        var amount = PositiveAmount(AmountText, row.Plan.Amount.Currency, errors);
        if (From < row.Plan.ValidFrom || From > row.Plan.ValidTo)
        {
            errors[PlanField.From] = Error(PlanCodes.MonthsInvalid);
        }

        var note = CheckedNote(errors, required: false);
        return errors.Count == 0 && amount is { } money
            ? new PlanFormCheck<ChangePlanAmountRequest>(errors, new ChangePlanAmountRequest(Id, money, From, Today, note))
            : new PlanFormCheck<ChangePlanAmountRequest>(errors, null);
    }

    /// <inheritdoc />
    protected override IReadOnlyList<SummaryLine> Summary(ChangePlanAmountRequest request, IStringLocalizer<SharedResource> localizer) =>
    [
        new("Plans.Summary.Plan", row.Describe(localizer, Culture)),
        new("Plans.Summary.NewAmount", MoneyFormatter.Format(request.Amount, Culture)),
        new("Plans.Summary.NewAmountFrom", MonthText.Format(request.From, Culture)),
        .. NoteLines(request.Note, "Plans.Summary.Note"),
    ];

    /// <inheritdoc />
    protected override Task<ApiResult> Send(PlansClient client, ChangePlanAmountRequest request, CancellationToken cancellationToken) =>
        client.ChangeAmountAsync(row.Plan.Id, request, cancellationToken);
}
