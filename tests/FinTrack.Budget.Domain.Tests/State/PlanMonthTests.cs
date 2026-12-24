using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Time;
using static FinTrack.Budget.Domain.Tests.State.PlanJournal;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>
/// What a plan did in one month (<see cref="PlanSchedule.StandingAt"/>, plan 2 C6, step 6): what it accrued, what was contributed in
/// the month, the effective part of the waivers dated in it, and the shortfall carried out of it. Today is 15 March 2026.
/// </summary>
public class PlanMonthTests
{
    private readonly PlanJournal journal = new(new DateOnly(2026, 3, 15));

    private int Days(int year, int month, int day) => new DateOnly(year, month, day).DayNumber - journal.Today.DayNumber;

    private static PlanMonth Row(YearMonth month, decimal accrued, decimal contributed, decimal waived, decimal carried) =>
        new(month, Pln(accrued), Pln(contributed), Pln(waived), Pln(carried));

    [Fact]
    public void TheExampleOf45_500AMonth_300PaidInTheFirstMonth_Carries200Out_AndThen700()
    {
        var plan = journal.Create(journal.Cushion, 500m, Month(2026, 2), day: Days(2026, 2, 3));
        var state = journal.Replay(plan, journal.Pay(journal.Cushion, 300m, plan, Days(2026, 2, 8)));
        var built = state.Plans.Single();

        PlanSchedule.StandingAt(built, Month(2026, 1)).ShouldBe(Row(Month(2026, 1), 0m, 0m, 0m, 0m));
        PlanSchedule.StandingAt(built, Month(2026, 2)).ShouldBe(Row(Month(2026, 2), 500m, 300m, 0m, 200m));
        PlanSchedule.StandingAt(built, Month(2026, 3)).ShouldBe(Row(Month(2026, 3), 500m, 0m, 0m, 700m));
        PlanSchedule.StandingAt(built, Month(2026, 3)).ShortfallCarriedOut.ShouldBe(state.StandingOf(built).DueNow);
    }

    [Fact]
    public void AMonthAfterThePlansEnd_AccruesNothing_AndCarriesTheShortfallOn()
    {
        var plan = journal.Create(journal.Cushion, 500m, Month(2026, 2), Month(2026, 2), Days(2026, 2, 3));
        var built = journal.Replay(plan, journal.Pay(journal.Cushion, 300m, plan, Days(2026, 2, 8))).Plans.Single();

        PlanSchedule.StandingAt(built, Month(2026, 3)).ShouldBe(Row(Month(2026, 3), 0m, 0m, 0m, 200m));
        PlanSchedule.StandingAt(built, Month(2026, 6)).ShouldBe(Row(Month(2026, 6), 0m, 0m, 0m, 200m));
    }

    [Fact]
    public void ASkipPause_AccruesNothingInItsMonth_AndTheEndStays()
    {
        var plan = journal.Create(journal.Cushion, 100m, Month(2026, 1), Month(2026, 4), Days(2026, 1, 1));
        var pause = journal.Pause(plan, Month(2026, 2), Month(2026, 2), PauseMode.Skip, Days(2026, 1, 20));
        var built = journal.Replay(plan, pause).Plans.Single();

        Enumerable.Range(1, 5).Select(month => PlanSchedule.StandingAt(built, Month(2026, month))).ShouldBe(
        [
            Row(Month(2026, 1), 100m, 0m, 0m, 100m),
            Row(Month(2026, 2), 0m, 0m, 0m, 100m),
            Row(Month(2026, 3), 100m, 0m, 0m, 200m),
            Row(Month(2026, 4), 100m, 0m, 0m, 300m),
            Row(Month(2026, 5), 0m, 0m, 0m, 300m),
        ]);
    }

    [Fact]
    public void AShiftPause_AccruesNothingInItsMonth_AndMovesTheEndLater()
    {
        var plan = journal.Create(journal.Cushion, 100m, Month(2026, 1), Month(2026, 4), Days(2026, 1, 1));
        var pause = journal.Pause(plan, Month(2026, 2), Month(2026, 2), PauseMode.Shift, Days(2026, 1, 20));
        var built = journal.Replay(plan, pause).Plans.Single();

        Enumerable.Range(1, 6).Select(month => PlanSchedule.StandingAt(built, Month(2026, month))).ShouldBe(
        [
            Row(Month(2026, 1), 100m, 0m, 0m, 100m),
            Row(Month(2026, 2), 0m, 0m, 0m, 100m),
            Row(Month(2026, 3), 100m, 0m, 0m, 200m),
            Row(Month(2026, 4), 100m, 0m, 0m, 300m),
            Row(Month(2026, 5), 100m, 0m, 0m, 400m),
            Row(Month(2026, 6), 0m, 0m, 0m, 400m),
        ]);
    }

    [Fact]
    public void AWaiver_SettlesOnlyEarlierMonths_AndIsEffectiveOnlyUpToWhatTheyLack()
    {
        var plan = journal.Create(journal.Cushion, 100m, Month(2026, 1), day: Days(2026, 1, 1));
        var written = journal.Waive(plan, 150m, Days(2026, 3, 15));
        var built = journal.Replay(plan, written).Plans.Single();

        PlanSchedule.StandingAt(built, Month(2026, 1)).ShouldBe(Row(Month(2026, 1), 100m, 0m, 0m, 100m));
        PlanSchedule.StandingAt(built, Month(2026, 2)).ShouldBe(Row(Month(2026, 2), 100m, 0m, 0m, 200m));
        PlanSchedule.StandingAt(built, Month(2026, 3)).ShouldBe(Row(Month(2026, 3), 100m, 0m, 150m, 150m));

        var tooMuch = journal.Replay(plan, journal.Waive(plan, 500m, Days(2026, 3, 15))).Plans.Single();
        PlanSchedule.StandingAt(tooMuch, Month(2026, 3)).ShouldBe(Row(Month(2026, 3), 100m, 0m, 200m, 100m));
    }

    [Fact]
    public void AWaiverInTheFirstMonth_IsVoid_ItNeverCoversItsOwnMonth()
    {
        var plan = journal.Create(journal.Cushion, 100m, Month(2026, 1), day: Days(2026, 1, 1));
        var built = journal.Replay(plan, journal.Waive(plan, 80m, Days(2026, 1, 20))).Plans.Single();

        PlanSchedule.StandingAt(built, Month(2026, 1)).ShouldBe(Row(Month(2026, 1), 100m, 0m, 0m, 100m));
    }

    [Fact]
    public void TwoWaivers_EachTakeWhatTheMonthsBeforeItStillLack_AndTheirMonthsSumToStandingsWaived()
    {
        var plan = journal.Create(journal.Cushion, 100m, Month(2026, 1), day: Days(2026, 1, 1));
        var state = journal.Replay(plan, journal.Waive(plan, 100m, Days(2026, 2, 10)), journal.Waive(plan, 500m, Days(2026, 3, 1)));
        var built = state.Plans.Single();

        PlanSchedule.StandingAt(built, Month(2026, 2)).ShouldBe(Row(Month(2026, 2), 100m, 0m, 100m, 100m));
        PlanSchedule.StandingAt(built, Month(2026, 3)).ShouldBe(Row(Month(2026, 3), 100m, 0m, 100m, 100m));
        state.StandingOf(built).Waived.ShouldBe(Pln(200m));
    }

    [Fact]
    public void ABackdatedContribution_IsCountedInItsOwnMonth_EvenBeforeThePlanStarts()
    {
        var plan = journal.Create(journal.Cushion, 500m, Month(2026, 2), day: Days(2026, 2, 3));
        var built = journal.Replay(plan, journal.Pay(journal.Cushion, 300m, plan, Days(2026, 1, 20))).Plans.Single();

        PlanSchedule.StandingAt(built, Month(2026, 1)).ShouldBe(Row(Month(2026, 1), 0m, 300m, 0m, 0m));
        PlanSchedule.StandingAt(built, Month(2026, 2)).ShouldBe(Row(Month(2026, 2), 500m, 0m, 0m, 200m));
    }

    [Fact]
    public void AContributionOnTheLastDayOfAMonth_IsThatMonthsAndOneOnTheFirstDayIsTheNext()
    {
        var plan = journal.Create(journal.Cushion, 100m, Month(2026, 1), day: Days(2026, 1, 1));
        var built = journal.Replay(plan, journal.Pay(journal.Cushion, 60m, plan, Days(2026, 1, 31)), journal.Pay(journal.Cushion, 25m, plan, Days(2026, 2, 1))).Plans.Single();

        PlanSchedule.StandingAt(built, Month(2026, 1)).Contributed.ShouldBe(Pln(60m));
        PlanSchedule.StandingAt(built, Month(2026, 2)).Contributed.ShouldBe(Pln(25m));
    }

    [Fact]
    public void DepositsAndTransfersIn_AreContributions_InReplayOrder_AndAReversedOneIsLeftOut()
    {
        var plan = journal.Create(journal.Cushion, 100m, Month(2026, 1), day: Days(2026, 1, 1));
        var deposit = journal.Pay(journal.Cushion, 300m, plan, Days(2026, 2, 8));
        var transfer = journal.Move(journal.Holiday, journal.Cushion, 40m, plan, Days(2026, 1, 24));
        var reversed = journal.Pay(journal.Cushion, 7m, plan, Days(2026, 2, 9));
        var built = journal.Replay(plan, deposit, transfer, reversed, journal.Reverse(reversed)).Plans.Single();

        built.Contributions.ShouldBe(
        [
            new PlanContribution(new DateOnly(2026, 1, 24), Pln(40m)),
            new PlanContribution(new DateOnly(2026, 2, 8), Pln(300m)),
        ]);
        built.Contributed.ShouldBe(Pln(340m));
        PlanSchedule.StandingAt(built, Month(2026, 1)).Contributed.ShouldBe(Pln(40m));
        PlanSchedule.StandingAt(built, Month(2026, 2)).Contributed.ShouldBe(Pln(300m));
    }

    [Fact]
    public void APlanWithoutContributions_HasAnEmptyList()
    {
        var plan = journal.Create(journal.Cushion, 100m, Month(2026, 1));

        journal.Replay(plan).Plans.Single().Contributions.ShouldBeEmpty();
    }

    [Fact]
    public void TheLimitCap_IsInTheAccrual_Month_ByMonth()
    {
        var limits = new LimitJournal(journal.Today);
        var opening = limits.Opening(limits.Cushion, 150m, new DateOnly(2025, 12, 1));
        var limit = limits.Limit(limits.Cushion, 200m, new DateOnly(2025, 12, 1));
        var plan = limits.Plan(limits.Cushion, 100m, Month(2026, 1), null, new DateOnly(2025, 12, 1));
        var deposit = limits.Deposit(limits.Cushion, 30m, new DateOnly(2026, 1, 10), plan);
        var built = limits.Replay(opening, limit, plan, deposit).Plans.Single();

        PlanSchedule.StandingAt(built, Month(2026, 1)).ShouldBe(Row(Month(2026, 1), 50m, 30m, 0m, 20m));
        PlanSchedule.StandingAt(built, Month(2026, 2)).ShouldBe(Row(Month(2026, 2), 20m, 0m, 0m, 40m));
        PlanSchedule.StandingAt(built, Month(2026, 2)).Accrued.ShouldBe(PlanSchedule.Accrual(built, Month(2026, 2)));
    }

    [Fact]
    public void ContributionsThatDoNotAddUpToContributed_AreABug()
    {
        var plan = journal.Replay(journal.Create(journal.Cushion, 100m, Month(2026, 1))).Plans.Single();

        Should.Throw<InvalidOperationException>(() => PlanSchedule.StandingAt(plan with { Contributed = Pln(300m) }, Month(2026, 1)));
        Should.Throw<InvalidOperationException>(() => PlanSchedule.ActivityIn(plan with { Contributed = Pln(300m) }, [Month(2026, 1)]));
        Should.Throw<InvalidOperationException>(() => PlanSchedule.StandingAt(
            plan with { Contributed = Pln(300m), Contributions = [new PlanContribution(new DateOnly(2026, 1, 5), Pln(299m))] },
            Month(2026, 1)));
        PlanSchedule.StandingAt(
            plan with { Contributed = Pln(300m), Contributions = [new PlanContribution(new DateOnly(2026, 1, 5), Pln(100m)), new PlanContribution(new DateOnly(2026, 1, 6), Pln(200m))] },
            Month(2026, 1)).Contributed.ShouldBe(Pln(300m));
    }

    [Fact]
    public void StandingsTotals_AreUnchanged_ByReadingEachWaiverOnItsOwn()
    {
        var plan = journal.Create(journal.Cushion, 100m, Month(2026, 1), day: Days(2026, 1, 1));
        var state = journal.Replay(plan, journal.Pay(journal.Cushion, 50m, plan, Days(2026, 1, 5)), journal.Waive(plan, 120m, Days(2026, 2, 1)), journal.Waive(plan, 120m, Days(2026, 3, 1)));
        var standing = state.StandingOf(state.Plans.Single());

        // The first waiver (February) takes the 50 that January still lacks (of 120); the second (March) what January and February still
        // lack after the contribution and the first waiver: 200 - 50 - 50 = 100 (of 120). Credit 50 + 150 = 200 of 300 accrued.
        standing.Waived.ShouldBe(Pln(150m));
        standing.DueNow.ShouldBe(Pln(100m));
    }
}
