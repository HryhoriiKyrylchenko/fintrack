using System.Globalization;
using FinTrack.Budget.Contracts.V1.Buckets;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Resources;
using FinTrack.Web.Settings;
using Microsoft.Extensions.Localization;
using MudBlazor;

namespace FinTrack.Web.Plans;

/// <summary>
/// Opens the plan dialogs for a page and reports what happened (plan 1b step 14): the list and the detail page offer the same
/// actions, so the dialog titles, the forms' starting values (today in the owner's time zone) and the snackbars are in one place.
/// Every method returns <c>true</c> when the Api accepted the write, so the page reloads.
/// </summary>
public sealed class PlanActions(
    IDialogService dialogs,
    ISnackbar snackbar,
    IStringLocalizer<SharedResource> localizer,
    PlansClient plans,
    OwnerSettingsState settings)
{
    private static readonly DialogOptions Options = new() { MaxWidth = MaxWidth.Small, FullWidth = true, CloseOnEscapeKey = true };

    private static CultureInfo Culture => CultureInfo.CurrentCulture;

    // The layout shows pages only with saved settings.
    private DateOnly Today => OwnerDate.Today(DateTimeOffset.UtcNow, settings.Settings!.TimeZone);

    /// <summary>The current month in the owner's time zone.</summary>
    public YearMonth CurrentMonth => YearMonth.FromDate(Today);

    /// <summary>Opens "Create a plan" over the buckets a plan can save into.</summary>
    public Task<bool> CreateAsync(IReadOnlyList<BucketDto> buckets) =>
        ShowAsync(new CreatePlanForm(Today, Culture), localizer["Plans.CreateTitle"], "Plans.Confirm.Create", "Plans.Done.Created", buckets: CreatePlanForm.Offered(buckets));

    /// <summary>Opens "Change the amount".</summary>
    public Task<bool> ChangeAmountAsync(PlanRow row) =>
        ShowAsync(new ChangePlanAmountForm(row, Today, Culture), localizer["Plans.ChangeAmountTitle", row.Describe(localizer, Culture)], "Plans.Confirm.ChangeAmount", "Plans.Done.AmountChanged");

    /// <summary>Opens "Set the end".</summary>
    public Task<bool> SetEndAsync(PlanRow row) =>
        ShowAsync(new SetPlanEndForm(row, Today, Culture), localizer["Plans.SetEndTitle", row.Describe(localizer, Culture)], "Plans.Confirm.SetEnd", "Plans.Done.EndSet");

    /// <summary>Opens "Waive the shortfall": the confirmation names the plan and the amount and says that no money moves (DESIGN 9).</summary>
    public Task<bool> WaiveAsync(PlanRow row) =>
        ShowAsync(new WaiveShortfallForm(row, Today, Culture), localizer["Plans.WaiveTitle", row.Describe(localizer, Culture)], "Plans.Confirm.Waive", "Plans.Done.Waived");

    /// <summary>Opens "Pause"; the plan's other pauses come from <paramref name="pauses"/>, or from the Api when <c>null</c>.</summary>
    public async Task<bool> PauseAsync(PlanRow row, IReadOnlyList<PlanPauseDto>? pauses)
    {
        var known = await PausesOfAsync(row, pauses).ConfigureAwait(false);
        return known is not null
            && await ShowAsync(PlanPauseForm.ForNew(row, known, Today, Culture), localizer["Plans.PauseTitle", row.Describe(localizer, Culture)], "Plans.Confirm.Pause", "Plans.Done.Paused").ConfigureAwait(false);
    }

    /// <summary>Opens "Change the pause" for <paramref name="pause"/>.</summary>
    public async Task<bool> ChangePauseAsync(PlanRow row, PlanPauseDto pause, IReadOnlyList<PlanPauseDto>? pauses)
    {
        var known = await PausesOfAsync(row, pauses).ConfigureAwait(false);
        return known is not null
            && await ShowAsync(PlanPauseForm.ForChange(row, pause, known, Today, Culture), localizer["Plans.ChangePauseTitle", row.Describe(localizer, Culture)], "Plans.Confirm.ChangePause", "Plans.Done.PauseChanged").ConfigureAwait(false);
    }

    /// <summary>Opens "Resume" for <paramref name="pause"/>.</summary>
    public async Task<bool> ResumeAsync(PlanRow row, PlanPauseDto pause, IReadOnlyList<PlanPauseDto>? pauses)
    {
        var known = await PausesOfAsync(row, pauses).ConfigureAwait(false);
        return known is not null
            && await ShowAsync(PlanPauseForm.ForResume(row, pause, known, Today, Culture), localizer["Plans.ResumeTitle", row.Describe(localizer, Culture)], "Plans.Confirm.Resume", "Plans.Done.Resumed").ConfigureAwait(false);
    }

    // A pause dialog checks overlaps against the plan's pauses, which only the detail has: the list asks for them first.
    private async Task<IReadOnlyList<PlanPauseDto>?> PausesOfAsync(PlanRow row, IReadOnlyList<PlanPauseDto>? pauses)
    {
        if (pauses is not null)
        {
            return pauses;
        }

        var detail = await plans.GetAsync(row.Plan.Id, CancellationToken.None).ConfigureAwait(false);
        if (detail.Value is { } found)
        {
            return found.Pauses;
        }

        snackbar.Add(SharedResource.ErrorText(localizer, ErrorInfo.From(detail), Culture), Severity.Error);
        return null;
    }

    private async Task<bool> ShowAsync(
        PlanForm form,
        string title,
        string confirmKey,
        string doneKey,
        IReadOnlyList<BucketDto>? buckets = null)
    {
        var parameters = new DialogParameters<PlanDialog>
        {
            { dialog => dialog.Form, form },
            { dialog => dialog.ConfirmKey, confirmKey },
            { dialog => dialog.Buckets, buckets ?? [] },
        };

        var reference = await dialogs.ShowAsync<PlanDialog>(title, parameters, Options).ConfigureAwait(false);
        if (await reference.Result.ConfigureAwait(false) is { Canceled: false })
        {
            snackbar.Add(localizer[doneKey], Severity.Success);
            return true;
        }

        return false;
    }
}
