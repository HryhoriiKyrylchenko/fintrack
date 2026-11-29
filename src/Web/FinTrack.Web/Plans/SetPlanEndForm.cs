using System.Globalization;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Api;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;

namespace FinTrack.Web.Plans;

/// <summary>
/// The values of the "End the plan" dialog (plan 1b step 14): the last month that accrues, or no end. The default is the current
/// month. An end before the plan's first month is <c>plan.months_invalid</c>; the end stops new months, not what is still owed.
/// </summary>
public sealed class SetPlanEndForm : PlanForm<SetPlanEndRequest>
{
    private readonly PlanRow row;

    /// <summary>A form for <paramref name="row"/>.</summary>
    public SetPlanEndForm(PlanRow row, DateOnly today, CultureInfo culture)
        : base(today, culture)
    {
        ArgumentNullException.ThrowIfNull(row);
        this.row = row;
        To = CurrentMonth;
    }

    /// <summary>The plan.</summary>
    public PlanRow Row => row;

    /// <summary>The last month that accrues, or <c>null</c> to remove the end.</summary>
    public YearMonth? To { get; set; }

    /// <inheritdoc />
    public override PlanFormCheck<SetPlanEndRequest> Check()
    {
        var errors = new Dictionary<string, ErrorInfo>(StringComparer.Ordinal);
        if (To < row.Plan.ValidFrom)
        {
            errors[PlanField.To] = Error(PlanCodes.MonthsInvalid);
        }

        var note = CheckedNote(errors, required: false);
        return errors.Count == 0
            ? new PlanFormCheck<SetPlanEndRequest>(errors, new SetPlanEndRequest(Id, Today, To, note))
            : new PlanFormCheck<SetPlanEndRequest>(errors, null);
    }

    /// <inheritdoc />
    protected override IReadOnlyList<SummaryLine> Summary(SetPlanEndRequest request, IStringLocalizer<SharedResource> localizer) =>
    [
        new("Plans.Summary.Plan", row.Describe(localizer, Culture)),
        new("Plans.Summary.NewEnd", MonthOrNoEnd(request.ValidTo, localizer)),
        .. NoteLines(request.Note, "Plans.Summary.Note"),
    ];

    /// <inheritdoc />
    protected override Task<ApiResult> Send(PlansClient client, SetPlanEndRequest request, CancellationToken cancellationToken) =>
        client.SetEndAsync(row.Plan.Id, request, cancellationToken);
}
