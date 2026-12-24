using FinTrack.Budget.Domain.Plans;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Time;
using static FinTrack.Budget.Domain.Tests.State.PlanJournal;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>
/// A plan's period table (plan 1b B19, step 13): which months it lists, what each accrued and settled, the part waivers settled and
/// each month's state, first match wins. Today is 15 March 2026. Invented numbers only.
/// </summary>
public class PlanPeriodTableTests
{
    private static readonly YearMonth January = Month(2026, 1);
    private static readonly YearMonth February = Month(2026, 2);
    private static readonly YearMonth March = Month(2026, 3);

    private readonly PlanJournal journal = new(new DateOnly(2026, 3, 15));

    [Fact]
    public void TheHolidayScenario_WaivesTheOldestMonth_LeavesTheNextUnpaid_AndSkipsTheCurrentOne()
    {
        var plan = journal.Create(journal.Holiday, 100m, January, day: -70);

        var rows = Periods(journal.Replay(plan, journal.Pause(plan, March, March, PauseMode.Skip), journal.Waive(plan, 100m)), plan.PlanId);

        rows.ShouldBe(
        [
            new PlanPeriodRow(January, Pln(100m), Pln(100m), Pln(100m), PlanPeriodState.Waived),
            new PlanPeriodRow(February, Pln(100m), Pln(0m), Pln(0m), PlanPeriodState.Unpaid),
            new PlanPeriodRow(March, Pln(0m), Pln(0m), Pln(0m), PlanPeriodState.Skipped),
        ]);
    }

    [Fact]
    public void Contributions_SettleTheOldestMonthsFirst_SoTheCurrentMonthIsPartlyPaid()
    {
        var plan = journal.Create(journal.Cushion, 100m, January, day: -70);

        var rows = Periods(journal.Replay(plan, journal.Pay(journal.Cushion, 250m, plan)), plan.PlanId);

        rows.Select(row => row.State).ShouldBe([PlanPeriodState.Paid, PlanPeriodState.Paid, PlanPeriodState.PartlyPaid]);
        rows.Select(row => row.Settled.Amount).ShouldBe([100m, 100m, 50m]);
        rows.ShouldAllBe(row => row.Waived.Amount == 0m);
    }

    [Fact]
    public void AMonthHalfPaidAndHalfWaived_IsWaived_AndTheNextOneTheWaiverOnlyPartlyCoveredIsPartlyPaid()
    {
        var plan = journal.Create(journal.Cushion, 100m, January, day: -70);

        // 50 paid, then a waiver of 100 in March: credit 150, in replay order, oldest month first.
        var rows = Periods(journal.Replay(plan, journal.Pay(journal.Cushion, 50m, plan, day: -60), journal.Waive(plan, 100m)), plan.PlanId);

        rows.ShouldBe(
        [
            new PlanPeriodRow(January, Pln(100m), Pln(100m), Pln(50m), PlanPeriodState.Waived),
            new PlanPeriodRow(February, Pln(100m), Pln(50m), Pln(50m), PlanPeriodState.PartlyPaid),
            new PlanPeriodRow(March, Pln(100m), Pln(0m), Pln(0m), PlanPeriodState.Unpaid),
        ]);
    }

    [Fact]
    public void APrepayment_SettlesFutureMonths_OldestFirst_AndTheyStayFuture()
    {
        var plan = journal.Create(journal.Cushion, 100m, January, Month(2026, 6), day: -70);

        var rows = Periods(journal.Replay(plan, journal.Pay(journal.Cushion, 450m, plan)), plan.PlanId);

        rows.Select(row => row.Month).ShouldBe([January, February, March, Month(2026, 4), Month(2026, 5), Month(2026, 6)]);
        rows.Select(row => row.State).ShouldBe(
            [PlanPeriodState.Paid, PlanPeriodState.Paid, PlanPeriodState.Paid, PlanPeriodState.Future, PlanPeriodState.Future, PlanPeriodState.Future]);
        rows.Select(row => row.Settled.Amount).ShouldBe([100m, 100m, 100m, 100m, 50m, 0m]);
        rows.Select(row => row.Accrued.Amount).ShouldAllBe(amount => amount == 100m);
    }

    [Fact]
    public void APlanWithoutAnEnd_StopsAtTheCurrentMonth_AndOneStartingLaterHasNoPeriods()
    {
        var open = journal.Create(journal.Cushion, 100m, January, day: -70);
        var later = journal.Create(journal.Holiday, 100m, Month(2026, 5));
        var laterWithEnd = journal.Create(journal.Holiday, 100m, Month(2026, 5), Month(2026, 6));

        var state = journal.Replay(open, later, laterWithEnd);

        Periods(state, open.PlanId).Select(row => row.Month).ShouldBe([January, February, March]);
        Periods(state, later.PlanId).ShouldBeEmpty();
        Periods(state, laterWithEnd.PlanId).Select(row => (row.Month, row.State)).ShouldBe(
            [(Month(2026, 5), PlanPeriodState.Future), (Month(2026, 6), PlanPeriodState.Future)]);
    }

    [Fact]
    public void AnOpenShiftPause_LeavesTheEndUnknown_SoTheTableStopsAtTheCurrentMonth()
    {
        var plan = journal.Create(journal.Cushion, 100m, January, Month(2026, 12), day: -70);

        var rows = Periods(journal.Replay(plan, journal.Pause(plan, February, null, PauseMode.Shift, day: -40)), plan.PlanId);

        rows.Select(row => (row.Month, row.Accrued.Amount, row.State)).ShouldBe(
        [
            (January, 100m, PlanPeriodState.Unpaid),
            (February, 0m, PlanPeriodState.Paused),
            (March, 0m, PlanPeriodState.Paused),
        ]);
    }

    [Fact]
    public void AClosedShiftPause_MovesTheLastRowLater()
    {
        var plan = journal.Create(journal.Cushion, 100m, January, Month(2026, 4), day: -70);

        var rows = Periods(journal.Replay(plan, journal.Pause(plan, February, February, PauseMode.Shift, day: -40)), plan.PlanId);

        rows.Select(row => (row.Month, row.State)).ShouldBe(
        [
            (January, PlanPeriodState.Unpaid),
            (February, PlanPeriodState.Paused),
            (March, PlanPeriodState.Unpaid),
            (Month(2026, 4), PlanPeriodState.Future),
            (Month(2026, 5), PlanPeriodState.Future),
        ]);
    }

    [Fact]
    public void AnEndBeforeTheStart_LeavesNoPeriods()
    {
        var plan = journal.Create(journal.Cushion, 100m, February, day: -40);

        var rows = Periods(journal.Replay(plan, journal.End(plan, January)), plan.PlanId);

        rows.ShouldBeEmpty();
    }

    [Fact]
    public void TheRowsThroughTheCurrentMonth_AgreeWithTheStanding()
    {
        var plan = journal.Create(journal.Cushion, 100m, January, Month(2026, 5), day: -70);
        var state = journal.Replay(
            plan,
            journal.Change(plan, 150m, March),
            journal.Pay(journal.Cushion, 30m, plan, day: -50),
            journal.Waive(plan, 120m));
        var standing = state.StandingOf(state.FindPlan(plan.PlanId)!);

        var rows = Periods(state, plan.PlanId);

        var throughNow = rows.Where(row => row.Month <= March).ToList();
        throughNow.Select(row => (row.Month, row.Accrued, row.Settled)).ShouldBe(standing.Periods.Select(period => (period.Month, period.Accrued, period.Settled)));
        throughNow.Sum(row => row.Accrued.Amount).ShouldBe(standing.Accrued.Amount);
        throughNow.Sum(row => (row.Accrued - row.Settled).Amount).ShouldBe(standing.DueNow.Amount);
        throughNow.Where(row => row.Month < March).Sum(row => (row.Accrued - row.Settled).Amount).ShouldBe(standing.Shortfall.Amount);
        rows.Sum(row => row.Waived.Amount).ShouldBe(standing.Waived.Amount);
    }

    [Fact]
    public void ThePeriodTable_AtTheLastMonthOfTheRange_Stops()
    {
        var plan = journal.Create(journal.Cushion, 100m, Month(9999, 11));

        var rows = PlanSchedule.Periods(journal.Replay(plan).Plans.Single(), YearMonth.MaxValue);

        rows.Select(row => row.Month).ShouldBe([Month(9999, 11), Month(9999, 12)]);
    }

    private static IReadOnlyList<PlanPeriodRow> Periods(BudgetState state, PlanId planId) =>
        PlanSchedule.Periods(state.FindPlan(planId)!, state.CurrentMonth);
}
