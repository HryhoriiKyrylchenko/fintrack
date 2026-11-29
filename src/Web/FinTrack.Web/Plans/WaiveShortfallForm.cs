using System.Globalization;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Web.Api;
using FinTrack.Web.Formatting;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Plans;

/// <summary>
/// The values of the "Waive the shortfall" dialog (plan 1b step 14, DESIGN 9): the amount, prefilled with the whole shortfall
/// the Api reports, and the reason, which is required. The amount may not exceed the shortfall (<c>plan.waiver_exceeds_shortfall</c>).
/// Nothing moves: the part is only written off.
/// </summary>
public sealed class WaiveShortfallForm : PlanForm<WaiveShortfallRequest>
{
    private readonly PlanRow row;

    /// <summary>A form for <paramref name="row"/>, whose shortfall is the amount's default.</summary>
    public WaiveShortfallForm(PlanRow row, DateOnly today, CultureInfo culture)
        : base(today, culture)
    {
        ArgumentNullException.ThrowIfNull(row);
        this.row = row;
        AmountText = MoneyInput.Edit(row.Plan.Shortfall, culture);
    }

    /// <summary>The plan.</summary>
    public PlanRow Row => row;

    /// <summary>The amount to waive as typed.</summary>
    public string? AmountText { get; set; }

    /// <inheritdoc />
    public override PlanFormCheck<WaiveShortfallRequest> Check()
    {
        var errors = new Dictionary<string, ErrorInfo>(StringComparer.Ordinal);
        var amount = PositiveAmount(AmountText, row.Plan.Shortfall.Currency, errors);
        if (amount is { } typed && typed > row.Plan.Shortfall)
        {
            errors[PlanField.Amount] = Error(PlanCodes.WaiverExceedsShortfall);
        }

        var note = CheckedNote(errors, required: true);
        return errors.Count == 0 && amount is { } money
            ? new PlanFormCheck<WaiveShortfallRequest>(errors, new WaiveShortfallRequest(Id, money, Today, note))
            : new PlanFormCheck<WaiveShortfallRequest>(errors, null);
    }

    /// <summary>DESIGN 9's confirmation: the question names the plan and the amount.</summary>
    public override string? SummaryTitle(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer["Plans.WaiveQuestion", MoneyFormatter.Format(ToRequest().Amount, Culture), row.Describe(localizer, Culture)];
    }

    /// <summary>Says that nothing moves.</summary>
    public override string? SummaryNote(IStringLocalizer<SharedResource> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer["Plans.WaiveNoMoney"];
    }

    /// <inheritdoc />
    protected override IReadOnlyList<SummaryLine> Summary(WaiveShortfallRequest request, IStringLocalizer<SharedResource> localizer) =>
    [
        new("Plans.Summary.Plan", row.Describe(localizer, Culture)),
        new("Plans.Summary.Waived", MoneyFormatter.Format(request.Amount, Culture)),
        .. NoteLines(request.Note, "Plans.Summary.Reason"),
    ];

    /// <inheritdoc />
    protected override Task<ApiResult> Send(PlansClient client, WaiveShortfallRequest request, CancellationToken cancellationToken) =>
        client.WaiveAsync(row.Plan.Id, request, cancellationToken);
}
