using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>A goal's forecast (plan 2 step 25, C16): the month the plans bring the bucket to its limit.</summary>
public class GoalForecastTests
{
    private static readonly DateOnly Today = new(2026, 3, 15);
    private static readonly YearMonth Current = new(2026, 3);

    private readonly LimitJournal journal = new(Today);

    [Fact]
    public void WhatIsDueNow_CountsInTheCurrentMonth_AndEachLaterMonthAddsItsAccrual()
    {
        // Scenario row 16: 2 800.00 held, 200.00 due, 500.00 a month, limit 5 000.00.
        var plan = journal.Plan(journal.Cushion, 500m, Current.AddMonths(-2));
        var entries = new JournalEntry[]
        {
            journal.Opening(journal.Cushion, 2000m, Day(-2, 1)),
            plan,
            journal.Deposit(journal.Cushion, 500m, Day(-2, 15), plan),
            journal.Deposit(journal.Cushion, 300m, Day(-1, 15), plan),
            journal.Pause(plan, Current, Current, PauseMode.Skip),
            journal.Limit(journal.Cushion, 5000m, Today),
        };

        var goal = Goal(entries, Current.AddMonths(10))!;

        goal.RequiredMonthly.ShouldBe(LimitJournal.Pln(200m));
        goal.ForecastMonth.ShouldBe(Current.AddMonths(4));
    }

    [Fact]
    public void APrepayment_IsNotCountedTwice()
    {
        // 300.00 paid ahead of a plan of 100.00: the next two months are settled already.
        var plan = journal.Plan(journal.Cushion, 100m, Current);

        Forecast(journal.Limit(journal.Cushion, 500m, Today), plan, journal.Deposit(journal.Cushion, 300m, Today, plan))
            .ShouldBe(Current.AddMonths(4));
    }

    [Fact]
    public void APlanStartingLater_Counts()
    {
        var plan = journal.Plan(journal.Cushion, 100m, Current.AddMonths(3));

        Forecast(journal.Limit(journal.Cushion, 200m, Today), plan).ShouldBe(Current.AddMonths(4));
    }

    [Fact]
    public void ThePlansOfTheBucket_ShareTheRoomInTheOrderTheyWereCreated()
    {
        // The first plan is prepaid for the next month, so that month brings only what is left of the room after it: nothing.
        var first = journal.Plan(journal.Cushion, 100m, Current);
        var second = journal.Plan(journal.Cushion, 100m, Current.Next());
        var entries = new JournalEntry[] { journal.Limit(journal.Cushion, 300m, Today), first, second, journal.Deposit(journal.Cushion, 200m, Today, first) };

        // April: room 100, all of it the first plan's (prepaid), so nothing new. May: the same room, the first plan's again, now to pay.
        Forecast(entries).ShouldBe(Current.AddMonths(2));
    }

    [Fact]
    public void AReachedLimit_IsTheCurrentMonth_AlsoWithoutPlans() =>
        Forecast(journal.Limit(journal.Cushion, 100m, Today), journal.Opening(journal.Cushion, 100m, Today)).ShouldBe(Current);

    [Fact]
    public void WithoutALimit_ThereIsNoForecast() =>
        Forecast(journal.Plan(journal.Cushion, 100m, Current)).ShouldBeNull();

    [Fact]
    public void PlansThatEndTooSoon_OrAreShiftedWithoutAnEnd_NeverGetThere()
    {
        var limit = journal.Limit(journal.Cushion, 1000m, Today);
        var ending = journal.Plan(journal.Cushion, 100m, Current, Current.AddMonths(3));
        Forecast(limit, ending).ShouldBeNull();

        var shifted = journal.Plan(journal.Cushion, 600m, Current, Current.AddMonths(12));
        Forecast(limit, shifted, journal.Pause(shifted, Current.Next(), null, PauseMode.Shift)).ShouldBeNull();
    }

    [Theory]
    [InlineData(1200, true)]
    [InlineData(1201, false)]
    public void TheProjection_LooksAtMost1200MonthsAhead(int monthsAhead, bool found)
    {
        // One grosz a month from the current one: the limit of n + 1 grosze is reached n months ahead.
        var plan = journal.Plan(journal.Cushion, 0.01m, Current);

        Forecast(journal.Limit(journal.Cushion, (monthsAhead + 1) * 0.01m, Today), plan)
            .ShouldBe(found ? Current.AddMonths(monthsAhead) : null);
    }

    [Fact]
    public void WithAWaivedShortfall_TheForecastIsTheMonthThePaymentsAfterItReachTheLimit()
    {
        // 500.00 a month from last month, its shortfall waived, limit 1 500.00: March, April and May bring 500.00 each.
        var plan = journal.Plan(journal.Cushion, 500m, Current.AddMonths(-1));
        var entries = new List<JournalEntry> { journal.Limit(journal.Cushion, 1500m, Day(-6, 1)), plan, journal.Waive(plan, 500m) };

        Forecast([.. entries]).ShouldBe(Current.AddMonths(2));

        for (var ahead = 0; ahead <= 2; ahead++)
        {
            var day = Today.AddMonths(ahead);
            var state = BudgetState.Replay([journal.Cushion], entries, day);
            state.StandingOf(state.Plans[0]).DueNow.ShouldBe(LimitJournal.Pln(500m));
            entries.Add(journal.Pay(journal.Cushion, LimitJournal.Pln(500m), day, plan.PlanId));

            var paid = BudgetState.Replay([journal.Cushion], entries, day);
            paid.StandingOf(paid.Plans[0]).DueNow.ShouldBe(LimitJournal.Pln(0m));
            paid.BalanceOf(journal.Cushion.BucketId).NetContributed.ShouldBe(LimitJournal.Pln(500m * (ahead + 1)));
        }
    }

    private static DateOnly Day(int monthsFromCurrent, int day) => new DateOnly(2026, 3, day).AddMonths(monthsFromCurrent);

    private Domain.Buckets.GoalStanding? Goal(IEnumerable<JournalEntry> entries, YearMonth target) =>
        journal.Replay([.. entries]).GoalOf(journal.Cushion.WithTargetMonth(target));

    private YearMonth? Forecast(params JournalEntry[] entries) => Goal(entries, Current.AddMonths(6))!.ForecastMonth;
}
