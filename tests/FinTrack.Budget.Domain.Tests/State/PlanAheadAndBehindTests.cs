using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using static FinTrack.Budget.Domain.Tests.State.PlanJournal;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>
/// What an automatic allocation asks of a plan besides its dues (plan 2 step 28): the month its shortfall goes back to, and whether it
/// still accrues after the current month and how much it can still settle, so that a prepayment has something to settle. Today is 15 March 2026.
/// </summary>
public class PlanAheadAndBehindTests
{
    private readonly PlanJournal journal = new(new DateOnly(2026, 3, 15));

    [Fact]
    public void AShortfall_GoesBackToTheOldestMonthNotFullySettled_AndNoneHasNoMonth()
    {
        var plan = journal.Create(journal.Cushion, 100m, Month(2025, 12), day: -70);

        Standing(plan).ShortfallSince.ShouldBe(Month(2025, 12));
        Standing(plan, journal.Pay(journal.Cushion, 150m, plan)).ShortfallSince.ShouldBe(Month(2026, 1));
        // Everything before March is settled: March itself is due, not a shortfall.
        Standing(plan, journal.Pay(journal.Cushion, 300m, plan)).ShortfallSince.ShouldBeNull();
        // A paused month accrues nothing, so it is never the oldest unsettled one.
        Standing(plan, journal.Pause(plan, Month(2026, 1), Month(2026, 1), PauseMode.Skip), journal.Pay(journal.Cushion, 100m, plan))
            .ShortfallSince.ShouldBe(Month(2026, 2));
    }

    [Fact]
    public void APlanWithoutAnEnd_WithALaterEnd_OrNotStartedYet_StillAccrues_AndAnEndedOneDoesNot()
    {
        Accrues(journal.Create(journal.Cushion, 100m, Month(2026, 1))).ShouldBeTrue();
        Accrues(journal.Create(journal.Cushion, 100m, Month(2026, 1), Month(2026, 4))).ShouldBeTrue();
        Accrues(journal.Create(journal.Cushion, 100m, Month(2026, 1), Month(2026, 3))).ShouldBeFalse();
        Accrues(journal.Create(journal.Cushion, 100m, Month(2026, 9))).ShouldBeTrue();
        Accrues(journal.Create(journal.Cushion, 100m, Month(2026, 9), Month(2026, 9))).ShouldBeTrue();
    }

    [Fact]
    public void APause_IsSteppedOver_AndOneWithoutAnEndLeavesNothingToAccrue()
    {
        var open = journal.Create(journal.Cushion, 100m, Month(2026, 1), day: -70);
        Accrues(open, journal.Pause(open, Month(2026, 3), Month(2026, 6), PauseMode.Skip)).ShouldBeTrue();
        Accrues(open, journal.Pause(open, Month(2026, 3), null, PauseMode.Skip)).ShouldBeFalse();
        Accrues(open, journal.Pause(open, Month(2026, 3), null, PauseMode.Shift)).ShouldBeFalse();
        // April still accrues before the open-ended pause.
        Accrues(open, journal.Pause(open, Month(2026, 5), null, PauseMode.Skip)).ShouldBeTrue();

        // To April: a skip pause uses it up, a shift pause moves it to May.
        var ends = journal.Create(journal.Cushion, 100m, Month(2026, 1), Month(2026, 4), day: -70);
        Accrues(ends, journal.Pause(ends, Month(2026, 4), Month(2026, 4), PauseMode.Skip)).ShouldBeFalse();
        Accrues(ends, journal.Pause(ends, Month(2026, 4), Month(2026, 4), PauseMode.Shift)).ShouldBeTrue();
    }

    [Fact]
    public void WhatAPlanCanStillSettle_IsEverythingThroughItsEnd_LessItsCredit()
    {
        // January to May at 100, from April at 150: 300 so far, 300 later.
        var plan = journal.Create(journal.Cushion, 100m, Month(2026, 1), Month(2026, 5), day: -70);
        var raised = journal.Change(plan, 150m, Month(2026, 4));
        Left(plan, raised).ShouldBe(600m);
        Left(plan, raised, journal.Pay(journal.Cushion, 120m, plan)).ShouldBe(480m);
        Left(plan, raised, journal.Pay(journal.Cushion, 450m, plan)).ShouldBe(150m);
        Left(plan, raised, journal.Pay(journal.Cushion, 700m, plan)).ShouldBe(0m);

        // One that has not started counts from its start; one that ended counts what is still due.
        Left(journal.Create(journal.Cushion, 100m, Month(2026, 9), Month(2026, 10))).ShouldBe(200m);
        Left(journal.Create(journal.Cushion, 100m, Month(2026, 1), Month(2026, 2), day: -70)).ShouldBe(200m);
    }

    [Fact]
    public void WhatAPlanCanStillSettle_FollowsItsPauses_AndHasNoBoundWithoutAKnownEnd()
    {
        Left(journal.Create(journal.Cushion, 100m, Month(2026, 1))).ShouldBeNull();

        var ends = journal.Create(journal.Cushion, 100m, Month(2026, 3), Month(2026, 6), day: -10);
        Left(ends, journal.Pause(ends, Month(2026, 4), Month(2026, 5), PauseMode.Skip)).ShouldBe(200m);
        Left(ends, journal.Pause(ends, Month(2026, 4), Month(2026, 5), PauseMode.Shift)).ShouldBe(400m);
        Left(ends, journal.Pause(ends, Month(2026, 5), null, PauseMode.Shift)).ShouldBeNull();
        Left(ends, journal.Pause(ends, Month(2026, 5), null, PauseMode.Skip)).ShouldBe(200m);
    }

    [Fact]
    public void WhatAPlanCanStillSettle_CountsWaivers_AndTheLimitCapOfTheMonthsSoFar()
    {
        // 500 through May; 150 of the 200 that January and February lack is written off.
        var plan = journal.Create(journal.Cushion, 100m, Month(2026, 1), Month(2026, 5), day: -70);
        Left(plan, journal.Waive(plan, 150m)).ShouldBe(350m);

        // A limit of 60 capped January to March at 60 each; April and May count in full, the bucket's room caps them elsewhere.
        var limit = LimitChanged.Create(
            JournalEntryId.From(Guid.CreateVersion7()), Owner, journal.Cushion.BucketId, Pln(60m), journal.Today.AddDays(-80), journal.Today, EntryInfo.None, FakeClock.DefaultStart).Value;
        Left(limit, plan).ShouldBe(380m);
    }

    [Fact]
    public void APlanThatStartsLater_IsPausedFromItsOwnFirstMonth_NotFromTheMonthAfterToday()
    {
        // The only month of the plan is skipped: nothing accrues, although the months before it have no pause.
        var plan = journal.Create(journal.Cushion, 100m, Month(2026, 9), Month(2026, 9));
        Accrues(plan, journal.Pause(plan, Month(2026, 9), Month(2026, 9), PauseMode.Skip)).ShouldBeFalse();
    }

    [Fact]
    public void AtTheLastMonthOfTheRange_NothingAccruesAfter_NothingIsLeftToSettleBeyond_AndNoGoalIsReached()
    {
        var plan = journal.Create(journal.Cushion, 100m, Month(9999, 11), Month(9999, 12));
        var stored = journal.Replay(plan).Plans.Single();

        PlanSchedule.AccruesAfter(stored, YearMonth.MaxValue).ShouldBeFalse();
        PlanSchedule.LeftToSettle(stored, YearMonth.MaxValue)!.Amount.ShouldBe(200m);
        PlanSchedule.StandingAt(stored, YearMonth.MaxValue).Accrued.ShouldBe(Pln(100m));
        PlanSchedule.FirstMonthReaching([stored], Pln(0m), Pln(1_000_000m), YearMonth.MaxValue).ShouldBeNull();
    }

    private decimal? Left(params JournalEntry[] entries) => PlanSchedule.LeftToSettle(journal.Replay(entries).Plans.Single(), Month(2026, 3))?.Amount;

    private PlanStanding Standing(params JournalEntry[] entries)
    {
        var state = journal.Replay(entries);
        return state.StandingOf(state.Plans.Single());
    }

    private bool Accrues(params JournalEntry[] entries) => PlanSchedule.AccruesAfter(journal.Replay(entries).Plans.Single(), Month(2026, 3));
}
