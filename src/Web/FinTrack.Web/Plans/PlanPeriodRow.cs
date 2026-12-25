using System.Globalization;
using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Web.Formatting;
using FinTrack.Web.Resources;
using Microsoft.Extensions.Localization;
using MudBlazor;

namespace FinTrack.Web.Plans;

/// <summary>
/// One month of a plan's period table as the screen shows it (plan 1b step 14): the state as a label with an icon (DESIGN 1.5:
/// never colour alone), whether it is the current month or an upcoming one, and the figures in words for the narrow layout. The
/// figures themselves are the Api's.
/// </summary>
/// <param name="Period">The month's row from the Api.</param>
/// <param name="Current">The current month in the owner's time zone.</param>
public sealed record PlanPeriodRow(PlanPeriodDto Period, YearMonth Current)
{
    /// <summary>The rows of a plan's period table, oldest first, as the Api gave them.</summary>
    public static IReadOnlyList<PlanPeriodRow> From(IReadOnlyList<PlanPeriodDto> periods, YearMonth current)
    {
        ArgumentNullException.ThrowIfNull(periods);
        return [.. periods.Select(period => new PlanPeriodRow(period, current))];
    }

    /// <summary>Whether the table needs a Waived column: some month had part of its amount waived.</summary>
    public static bool AnyWaived(IReadOnlyList<PlanPeriodRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Any(row => row.HasWaived);
    }

    /// <summary>Whether the legend explaining "Paused" and "Skipped" is needed: some month is in one of those states.</summary>
    public static bool AnyPauseState(IReadOnlyList<PlanPeriodRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Any(row => row.Period.State is PlanPeriodState.Paused or PlanPeriodState.Skipped);
    }

    /// <summary>Whether the table has an upcoming month, which the caption about the projection is for.</summary>
    public static bool AnyUpcoming(IReadOnlyList<PlanPeriodRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Any(row => row.IsUpcoming);
    }

    /// <summary>Whether this is the current month.</summary>
    public bool IsCurrent => Period.Month == Current;

    /// <summary>Whether the month is after the current one: a projection, shown muted.</summary>
    public bool IsUpcoming => Period.State == PlanPeriodState.Future;

    /// <summary>Whether part of the month was settled by a waiver: only then is a waived amount shown.</summary>
    public bool HasWaived => Period.Waived.Amount > 0m;

    /// <summary>The resource key of the state's label.</summary>
    public string LabelKey => Period.State switch
    {
        PlanPeriodState.Paid => "Plans.Period.Paid",
        PlanPeriodState.PartlyPaid => "Plans.Period.PartlyPaid",
        PlanPeriodState.Unpaid => "Plans.Period.Unpaid",
        PlanPeriodState.Waived => "Plans.Period.Waived",
        PlanPeriodState.Paused => "Plans.Period.Paused",
        PlanPeriodState.Skipped => "Plans.Period.Skipped",
        PlanPeriodState.CappedByLimit => "Plans.Period.CappedByLimit",
        PlanPeriodState.Future => "Plans.Period.Future",
        _ => throw new ArgumentOutOfRangeException(nameof(Period), Period.State, "Unknown period state."),
    };

    /// <summary>The state's Material icon, so the state never rests on colour alone.</summary>
    public string Icon => Period.State switch
    {
        PlanPeriodState.Paid => Icons.Material.Outlined.CheckCircle,
        PlanPeriodState.PartlyPaid => Icons.Material.Outlined.Contrast,
        PlanPeriodState.Unpaid => Icons.Material.Outlined.RadioButtonUnchecked,
        PlanPeriodState.Waived => Icons.Material.Outlined.TaskAlt,
        PlanPeriodState.Paused => Icons.Material.Outlined.PauseCircle,
        PlanPeriodState.Skipped => Icons.Material.Outlined.SkipNext,
        PlanPeriodState.CappedByLimit => Icons.Material.Outlined.Flag,
        PlanPeriodState.Future => Icons.Material.Outlined.Schedule,
        _ => throw new ArgumentOutOfRangeException(nameof(Period), Period.State, "Unknown period state."),
    };

    /// <summary>The label's colour: success for a paid month, the default otherwise (the icon and text carry the meaning).</summary>
    public Color Color => Period.State == PlanPeriodState.Paid ? Color.Success : Color.Default;

    /// <summary>The month as every screen shows it (<see cref="MonthText"/>).</summary>
    public string MonthLabel(CultureInfo culture) => MonthText.Format(Period.Month, culture);

    /// <summary>"Accrued X, settled Y" for the narrow layout.</summary>
    public string FiguresText(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return localizer["Plans.Period.Figures", MoneyFormatter.Format(Period.Accrued, culture), MoneyFormatter.Format(Period.Settled, culture)];
    }

    /// <summary>"Waived Z" when something was waived, otherwise <c>null</c>.</summary>
    public string? WaivedText(IStringLocalizer<SharedResource> localizer, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        return HasWaived ? localizer["Plans.Period.WaivedFigure", MoneyFormatter.Format(Period.Waived, culture)].Value : null;
    }
}

/// <summary>A plan status as a label: its resource key, icon and colour (plan 1b step 14); a shortfall is a separate label, not a status.</summary>
/// <param name="LabelKey">The resource key of the label.</param>
/// <param name="Icon">The Material icon.</param>
/// <param name="Color">The chip colour.</param>
public sealed record PlanStatusStyle(string LabelKey, string Icon, Color Color)
{
    /// <summary>The label of <paramref name="status"/>.</summary>
    public static PlanStatusStyle For(PlanStatus status) => status switch
    {
        PlanStatus.Active => new("Plans.Status.Active", Icons.Material.Outlined.Autorenew, Color.Default),
        PlanStatus.Paused => new("Plans.Status.Paused", Icons.Material.Outlined.PauseCircle, Color.Default),
        PlanStatus.LimitReached => new("Plans.Status.LimitReached", Icons.Material.Outlined.Flag, Color.Success),
        PlanStatus.Ended => new("Plans.Status.Ended", Icons.Material.Outlined.EventAvailable, Color.Default),
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown plan status."),
    };
}
