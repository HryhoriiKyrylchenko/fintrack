using FinTrack.Budget.Contracts.V1.Plans;
using FinTrack.Web.Plans;
using MudBlazor;
using static FinTrack.Web.Tests.Plans.PlanTestSupport;

namespace FinTrack.Web.Tests.Plans;

/// <summary>The plan's month-by-month table (plan 1b step 14): each state as a label with an icon, the current and upcoming months, and waived amounts.</summary>
public class PlanPeriodRowTests
{
    public static TheoryData<PlanPeriodState, string, string, Color> States => new()
    {
        { PlanPeriodState.Paid, "Plans.Period.Paid", Icons.Material.Outlined.CheckCircle, Color.Success },
        { PlanPeriodState.PartlyPaid, "Plans.Period.PartlyPaid", Icons.Material.Outlined.Contrast, Color.Default },
        { PlanPeriodState.Unpaid, "Plans.Period.Unpaid", Icons.Material.Outlined.RadioButtonUnchecked, Color.Default },
        { PlanPeriodState.Waived, "Plans.Period.Waived", Icons.Material.Outlined.TaskAlt, Color.Default },
        { PlanPeriodState.Paused, "Plans.Period.Paused", Icons.Material.Outlined.PauseCircle, Color.Default },
        { PlanPeriodState.Skipped, "Plans.Period.Skipped", Icons.Material.Outlined.SkipNext, Color.Default },
        { PlanPeriodState.CappedByLimit, "Plans.Period.CappedByLimit", Icons.Material.Outlined.Flag, Color.Default },
        { PlanPeriodState.Future, "Plans.Period.Future", Icons.Material.Outlined.Schedule, Color.Default },
    };

    public static TheoryData<PlanPeriodState, string> Texts => new()
    {
        { PlanPeriodState.Paid, "Paid" },
        { PlanPeriodState.PartlyPaid, "Partly paid" },
        { PlanPeriodState.Unpaid, "Unpaid" },
        { PlanPeriodState.Waived, "Waived" },
        { PlanPeriodState.Paused, "Paused - end moves" },
        { PlanPeriodState.Skipped, "Skipped - end stays" },
        { PlanPeriodState.CappedByLimit, "Capped by the limit" },
        { PlanPeriodState.Future, "Upcoming" },
    };

    [Theory]
    [MemberData(nameof(States))]
    public void EveryState_HasItsLabelKey_ItsIcon_AndItsColour(PlanPeriodState state, string labelKey, string icon, Color color)
    {
        var row = new PlanPeriodRow(Period(M(2026, 10), state), M(2026, 11));

        row.LabelKey.ShouldBe(labelKey);
        row.Icon.ShouldBe(icon);
        row.Color.ShouldBe(color);
    }

    [Theory]
    [MemberData(nameof(Texts))]
    public void EveryStatesLabel_IsInTheResources(PlanPeriodState state, string text) =>
        L[new PlanPeriodRow(Period(M(2026, 10), state), M(2026, 11)).LabelKey].Value.ShouldBe(text);

    [Fact]
    public void EveryStateHasADistinctIcon_SoNoStateRestsOnColourAlone() =>
        Enum.GetValues<PlanPeriodState>()
            .Select(state => new PlanPeriodRow(Period(M(2026, 10), state), M(2026, 11)).Icon)
            .Distinct().Count().ShouldBe(Enum.GetValues<PlanPeriodState>().Length);

    [Fact]
    public void OnlyAFutureMonth_IsUpcoming_AndOnlyTheCurrentMonthIsThisMonth()
    {
        var current = M(2026, 11);

        new PlanPeriodRow(Period(M(2026, 12), PlanPeriodState.Future), current).IsUpcoming.ShouldBeTrue();
        new PlanPeriodRow(Period(M(2026, 11), PlanPeriodState.Unpaid), current).IsUpcoming.ShouldBeFalse();
        new PlanPeriodRow(Period(M(2026, 11), PlanPeriodState.Unpaid), current).IsCurrent.ShouldBeTrue();
        new PlanPeriodRow(Period(M(2026, 10), PlanPeriodState.Paid), current).IsCurrent.ShouldBeFalse();
        new PlanPeriodRow(Period(M(2026, 12), PlanPeriodState.Future), current).IsCurrent.ShouldBeFalse();
    }

    [Fact]
    public void AWaivedAmount_IsShown_OnlyAboveZero()
    {
        var none = new PlanPeriodRow(Period(M(2026, 10), PlanPeriodState.Paid, waived: 0m), M(2026, 11));
        var some = new PlanPeriodRow(Period(M(2026, 10), PlanPeriodState.Waived, settled: 500m, waived: 125m), M(2026, 11));

        none.HasWaived.ShouldBeFalse();
        none.WaivedText(L, English).ShouldBeNull();
        some.HasWaived.ShouldBeTrue();
        some.WaivedText(L, English).ShouldBe("Waived PLN\u00A0125.00");
    }

    [Fact]
    public void TheNarrowRow_ReadsAccruedAndSettled()
    {
        var row = new PlanPeriodRow(Period(M(2026, 10), PlanPeriodState.PartlyPaid, accrued: 500m, settled: 200m), M(2026, 11));

        row.FiguresText(L, English).ShouldBe("Accrued PLN\u00A0500.00, settled PLN\u00A0200.00");
        row.MonthLabel(English).ShouldBe("October 2026");
    }

    [Fact]
    public void TheWaivedColumn_IsNeeded_OnlyWhenSomeMonthHasAWaiver()
    {
        var current = M(2026, 11);
        var plain = PlanPeriodRow.From([Period(M(2026, 9), PlanPeriodState.Paid), Period(M(2026, 10), PlanPeriodState.Unpaid)], current);
        var waived = PlanPeriodRow.From([Period(M(2026, 9), PlanPeriodState.Paid), Period(M(2026, 10), PlanPeriodState.Waived, settled: 500m, waived: 10m)], current);

        PlanPeriodRow.AnyWaived(plain).ShouldBeFalse();
        PlanPeriodRow.AnyWaived(waived).ShouldBeTrue();
        waived.Select(row => row.Period.Month).ShouldBe([M(2026, 9), M(2026, 10)]);
    }

    [Fact]
    public void TheLegend_IsNeeded_OnlyForPausedOrSkippedMonths_AndTheCaptionOnlyForUpcomingOnes()
    {
        var current = M(2026, 11);
        var plain = PlanPeriodRow.From([Period(M(2026, 10), PlanPeriodState.Paid)], current);
        var skipped = PlanPeriodRow.From([Period(M(2026, 10), PlanPeriodState.Paid), Period(M(2026, 11), PlanPeriodState.Skipped)], current);
        var paused = PlanPeriodRow.From([Period(M(2026, 11), PlanPeriodState.Paused), Period(M(2026, 12), PlanPeriodState.Future)], current);

        PlanPeriodRow.AnyPauseState(plain).ShouldBeFalse();
        PlanPeriodRow.AnyPauseState(skipped).ShouldBeTrue();
        PlanPeriodRow.AnyPauseState(paused).ShouldBeTrue();
        PlanPeriodRow.AnyUpcoming(plain).ShouldBeFalse();
        PlanPeriodRow.AnyUpcoming(skipped).ShouldBeFalse();
        PlanPeriodRow.AnyUpcoming(paused).ShouldBeTrue();
    }

    [Theory]
    [InlineData(PlanStatus.Active, "Plans.Status.Active", "Active")]
    [InlineData(PlanStatus.Paused, "Plans.Status.Paused", "Paused")]
    [InlineData(PlanStatus.LimitReached, "Plans.Status.LimitReached", "Goal reached")]
    [InlineData(PlanStatus.Ended, "Plans.Status.Ended", "Ended")]
    public void EveryStatus_HasALabel(PlanStatus status, string key, string text)
    {
        var style = PlanStatusStyle.For(status);

        style.LabelKey.ShouldBe(key);
        L[key].Value.ShouldBe(text);
    }

    [Fact]
    public void TheStatusIcons_AreDistinct_AndOnlyAGoalReachedIsGreen()
    {
        var styles = Enum.GetValues<PlanStatus>().Select(PlanStatusStyle.For).ToList();

        styles.Select(style => style.Icon).Distinct().Count().ShouldBe(styles.Count);
        PlanStatusStyle.For(PlanStatus.Active).Icon.ShouldBe(Icons.Material.Outlined.Autorenew);
        PlanStatusStyle.For(PlanStatus.Paused).Icon.ShouldBe(Icons.Material.Outlined.PauseCircle);
        PlanStatusStyle.For(PlanStatus.LimitReached).Icon.ShouldBe(Icons.Material.Outlined.Flag);
        PlanStatusStyle.For(PlanStatus.Ended).Icon.ShouldBe(Icons.Material.Outlined.EventAvailable);
        styles.Where(style => style.Color == Color.Success).Select(style => style.LabelKey).ShouldBe(["Plans.Status.LimitReached"]);
    }
}
