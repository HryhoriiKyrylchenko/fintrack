using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Time;
using static FinTrack.Budget.Domain.Tests.State.LimitJournal;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>
/// The limit cap of plans (ARCHITECTURE 4.5, 4.6, plan 1b B12): a month accrues at most the room left on its first day (the limit then
/// minus <c>NetContributed</c> at the end of the month before), shared by the bucket's plans in the order they were created; the cap
/// changes only the amount, never the months. Today is in June 2026. Invented numbers only.
/// </summary>
public class LimitCapTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);
    private static readonly YearMonth March = Month(2026, 3);
    private static readonly YearMonth April = Month(2026, 4);
    private static readonly YearMonth May = Month(2026, 5);
    private static readonly YearMonth June = Month(2026, 6);

    private readonly LimitJournal journal = new(Today);

    [Fact]
    public void WithoutALimit_APlanAccruesItsAmount_WhateverTheBucketHolds()
    {
        var plan = journal.Plan(journal.Cushion, 100m, March);

        var state = journal.Replay(plan, journal.Deposit(journal.Cushion, 10_000m, March.FirstDay));

        Accruals(state, plan, March, June).ShouldBe([100m, 100m, 100m, 100m]);
        state.StandingOf(state.FindPlan(plan.PlanId)!).Periods.ShouldAllBe(period => !period.CappedByLimit);
    }

    [Fact]
    public void AMonthAccruesAtMostTheRoomLeftOnItsFirstDay()
    {
        var plan = journal.Plan(journal.Cushion, 100m, March);

        var state = journal.Replay(
            plan,
            journal.Limit(journal.Cushion, 250m, new DateOnly(2026, 2, 1)),
            journal.Deposit(journal.Cushion, 120m, new DateOnly(2026, 3, 10)),
            journal.Deposit(journal.Cushion, 80m, new DateOnly(2026, 4, 30)),
            journal.Deposit(journal.Cushion, 40m, new DateOnly(2026, 5, 1)));

        // March: room 250; April: 250 - 120; May: 250 - 200; June: 250 - 240.
        Accruals(state, plan, March, June).ShouldBe([100m, 100m, 50m, 10m]);
        var standing = state.StandingOf(state.FindPlan(plan.PlanId)!);
        standing.Periods.Select(period => period.CappedByLimit).ShouldBe([false, false, true, true]);
        standing.Accrued.ShouldBe(Pln(260m));
        standing.Status.ShouldBe(PlanStatus.Active);
    }

    [Fact]
    public void AFullBucket_StopsThePlan_AndItsStatusIsLimitReached()
    {
        var plan = journal.Plan(journal.Cushion, 100m, March);

        var state = journal.Replay(
            plan,
            journal.Limit(journal.Cushion, 300m, new DateOnly(2026, 2, 1)),
            journal.Deposit(journal.Cushion, 300m, new DateOnly(2026, 4, 20), plan));

        Accruals(state, plan, March, June).ShouldBe([100m, 100m, 0m, 0m]);
        var standing = state.StandingOf(state.FindPlan(plan.PlanId)!);
        standing.Status.ShouldBe(PlanStatus.LimitReached);
        standing.IsActive.ShouldBeTrue();
        standing.DueNow.ShouldBe(Pln(0m));
        standing.Prepaid.ShouldBe(Pln(100m));
        standing.Periods.Select(period => period.CappedByLimit).ShouldBe([false, false, true, true]);
    }

    [Fact]
    public void ABucketAboveItsLimit_LeavesNoRoom_NotANegativeOne()
    {
        var plan = journal.Plan(journal.Cushion, 100m, May);

        var state = journal.Replay(
            plan,
            journal.Opening(journal.Cushion, 500m, new DateOnly(2026, 1, 5)),
            journal.Limit(journal.Cushion, 200m, new DateOnly(2026, 1, 5)));

        Accruals(state, plan, May, June).ShouldBe([0m, 0m]);
    }

    [Fact]
    public void TwoPlansOfOneBucket_ShareTheRoom_InTheOrderTheyWereCreated()
    {
        var first = journal.Plan(journal.Cushion, 30m, May);
        var second = journal.Plan(journal.Cushion, 40m, May);
        var other = journal.Plan(journal.Holiday, 40m, May);
        JournalEntry[] money =
        [
            journal.Limit(journal.Cushion, 250m, new DateOnly(2026, 2, 1)),
            journal.Limit(journal.Holiday, 250m, new DateOnly(2026, 2, 1)),
            journal.Deposit(journal.Cushion, 200m, new DateOnly(2026, 4, 2)),
            journal.Deposit(journal.Holiday, 200m, new DateOnly(2026, 4, 2)),
        ];

        var state = journal.Replay([first, second, other, .. money]);

        Accruals(state, first, May, May).ShouldBe([30m]);
        Accruals(state, second, May, May).ShouldBe([20m]);
        Accruals(state, other, May, May).ShouldBe([40m]);

        var later = new LimitJournal(Today);
        var big = later.Plan(later.Cushion, 40m, May);
        var small = later.Plan(later.Cushion, 30m, May);
        var swapped = later.Replay(
            small,
            big,
            later.Limit(later.Cushion, 250m, new DateOnly(2026, 2, 1)),
            later.Deposit(later.Cushion, 200m, new DateOnly(2026, 4, 2)));
        Accruals(swapped, big, May, May).ShouldBe([40m]);
        Accruals(swapped, small, May, May).ShouldBe([10m]);
    }

    [Fact]
    public void AnEarlierPlanTakesItsUncappedAmount_AndOnlyInMonthsItAccrues()
    {
        var paused = journal.Plan(journal.Cushion, 30m, March);
        var second = journal.Plan(journal.Cushion, 40m, March);

        var state = journal.Replay(
            paused,
            second,
            journal.Pause(paused, May, May, PauseMode.Skip),
            journal.Limit(journal.Cushion, 50m, new DateOnly(2026, 2, 1)));

        // March, April and June: room 50, of which the first plan takes 30; May: the first plan is paused.
        Accruals(state, second, March, June).ShouldBe([20m, 20m, 40m, 20m]);
        Accruals(state, paused, March, June).ShouldBe([30m, 30m, 0m, 30m]);
    }

    [Fact]
    public void ALimitDatedOnTheFirst_CapsThatMonth_AndOneDatedOnTheSecondDoesNot()
    {
        var plan = journal.Plan(journal.Cushion, 100m, April);
        var deposit = journal.Deposit(journal.Cushion, 200m, new DateOnly(2026, 4, 10));

        var onTheFirst = journal.Replay(plan, deposit, journal.Limit(journal.Cushion, 200m, May.FirstDay));
        Accruals(onTheFirst, plan, April, June).ShouldBe([100m, 0m, 0m]);

        var onTheSecond = journal.Replay(plan, deposit, journal.Limit(journal.Cushion, 200m, May.FirstDay.AddDays(1)));
        Accruals(onTheSecond, plan, April, June).ShouldBe([100m, 100m, 0m]);
    }

    [Fact]
    public void ARemovedLimit_CapsNothingFromItsDate()
    {
        var plan = journal.Plan(journal.Cushion, 100m, April);

        var state = journal.Replay(
            plan,
            journal.Limit(journal.Cushion, 100m, new DateOnly(2026, 2, 1)),
            journal.Deposit(journal.Cushion, 100m, new DateOnly(2026, 3, 1)),
            journal.Limit(journal.Cushion, null, May.FirstDay));

        Accruals(state, plan, April, June).ShouldBe([0m, 100m, 100m]);
    }

    [Fact]
    public void ACappedMonth_StillUsesUpOneOfThePlansMonths_AndTheEndStays()
    {
        var plan = journal.Plan(journal.Cushion, 100m, March, May);

        var state = journal.Replay(
            plan,
            journal.Limit(journal.Cushion, 100m, new DateOnly(2026, 2, 1)),
            journal.Deposit(journal.Cushion, 100m, new DateOnly(2026, 3, 5)),
            journal.Limit(journal.Cushion, 1000m, May.FirstDay));

        var built = state.FindPlan(plan.PlanId)!;
        PlanSchedule.EffectiveEnd(built).ShouldBe(May);
        Accruals(state, plan, March, June).ShouldBe([100m, 0m, 100m, 0m]);
        var standing = state.StandingOf(built);
        standing.Status.ShouldBe(PlanStatus.Ended);
        standing.Accrued.ShouldBe(Pln(200m));
        standing.Periods.Select(period => period.Month).ShouldBe([March, April, May]);
    }

    [Fact]
    public void APausedOrEndedPlan_KeepsItsStatus_ThoughTheBucketIsFull()
    {
        var paused = journal.Plan(journal.Cushion, 100m, March);
        var ended = journal.Plan(journal.Cushion, 100m, March, May);
        var future = journal.Plan(journal.Cushion, 100m, June.Next());

        var state = journal.Replay(
            paused,
            ended,
            future,
            journal.Pause(paused, June, null, PauseMode.Skip),
            journal.Limit(journal.Cushion, 100m, new DateOnly(2026, 2, 1)),
            journal.Deposit(journal.Cushion, 100m, new DateOnly(2026, 2, 1)));

        state.StandingOf(state.FindPlan(paused.PlanId)!).Status.ShouldBe(PlanStatus.Paused);
        state.StandingOf(state.FindPlan(ended.PlanId)!).Status.ShouldBe(PlanStatus.Ended);
        state.StandingOf(state.FindPlan(future.PlanId)!).Status.ShouldBe(PlanStatus.Active);
    }

    [Fact]
    public void TheCap_LowersWhatIsDue_AndAShortfallOfEarlierMonthsStays()
    {
        var plan = journal.Plan(journal.Cushion, 100m, April);

        var state = journal.Replay(
            plan,
            journal.Limit(journal.Cushion, 150m, new DateOnly(2026, 2, 1)),
            journal.Deposit(journal.Cushion, 150m, new DateOnly(2026, 5, 3)));

        // April and May accrue 100 each (nothing was in the bucket at the end of March and April); June has no room.
        var standing = state.StandingOf(state.FindPlan(plan.PlanId)!);
        standing.Accrued.ShouldBe(Pln(200m));
        standing.DueNow.ShouldBe(Pln(200m));
        standing.Shortfall.ShouldBe(Pln(200m));
        standing.Status.ShouldBe(PlanStatus.LimitReached);
    }

    [Fact]
    public void AWaiverOrAShortfall_IsMeasuredOnTheCappedMonths()
    {
        var plan = journal.Plan(journal.Cushion, 100m, April);

        var state = journal.Replay(
            plan,
            journal.Limit(journal.Cushion, 120m, new DateOnly(2026, 2, 1)),
            journal.Deposit(journal.Cushion, 100m, new DateOnly(2026, 4, 3), plan));

        // April 100 (nothing held at the end of March), May 20 (room 120 - 100), 100 of it paid: the shortfall at June is 20.
        PlanSchedule.ShortfallAt(state.FindPlan(plan.PlanId)!, June).ShouldBe(Pln(20m));
    }

    [Fact]
    public void ALimitDatedInThePast_ChangesThatMonthsCap_AndThePastPeriodComparisonFindsTheMonth()
    {
        var plan = journal.Plan(journal.Cushion, 100m, March);
        var deposit = journal.Deposit(journal.Cushion, 100m, new DateOnly(2026, 3, 10));
        var before = journal.Replay(plan, deposit);

        before.FirstPastPeriodChange(journal.Replay(plan, deposit, journal.Limit(journal.Cushion, 150m, new DateOnly(2026, 4, 1)))).ShouldBe(April);
        // Dated after May's first day, it caps only June, the current month.
        before.FirstPastPeriodChange(journal.Replay(plan, deposit, journal.Limit(journal.Cushion, 150m, new DateOnly(2026, 5, 2)))).ShouldBeNull();
        before.FirstPastPeriodChange(journal.Replay(plan, deposit, journal.Limit(journal.Cushion, 200m, new DateOnly(2026, 3, 1)))).ShouldBeNull();
    }

    private static decimal[] Accruals(BudgetState state, PlanCreated plan, YearMonth from, YearMonth to)
    {
        var built = state.FindPlan(plan.PlanId)!;
        var accruals = new List<decimal>();
        for (var month = from; month <= to; month = month.Next())
        {
            accruals.Add(PlanSchedule.Accrual(built, month).Amount);
        }

        return [.. accruals];
    }
}
