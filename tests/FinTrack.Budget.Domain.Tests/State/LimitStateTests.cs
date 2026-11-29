using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.State;
using static FinTrack.Budget.Domain.Tests.State.LimitJournal;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>
/// The limit history and <see cref="BudgetState.LimitBreaches"/> (ARCHITECTURE 4.6, plan 1b B12): the limit in force on a day, the
/// entries that are checked and those that are not, always against <c>NetContributed</c>. Invented numbers only.
/// </summary>
public class LimitStateTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);
    private static readonly DateOnly May10 = new(2026, 5, 10);
    private static readonly DateOnly May20 = new(2026, 5, 20);
    private static readonly DateOnly June1 = new(2026, 6, 1);

    private readonly LimitJournal journal = new(Today);

    [Fact]
    public void WithoutALimitChange_ThereIsNoLimit_AndNothingBreaches()
    {
        var state = journal.Replay(journal.Deposit(journal.Cushion, 1_000_000m, May10));

        state.LimitOn(journal.Cushion.BucketId, Today).ShouldBeNull();
        state.LimitsOf(journal.Cushion.BucketId).ShouldBeEmpty();
        state.LimitBreaches.ShouldBeEmpty();
    }

    [Fact]
    public void TheLimitInForce_IsTheLatestChangeDatedOnOrBeforeTheDay()
    {
        var state = journal.Replay(
            journal.Limit(journal.Cushion, 300m, May20),
            journal.Limit(journal.Cushion, 100m, May10),
            journal.Limit(journal.Cushion, null, June1));

        state.LimitOn(journal.Cushion.BucketId, May10.AddDays(-1)).ShouldBeNull();
        state.LimitOn(journal.Cushion.BucketId, May10).ShouldBe(Pln(100m));
        state.LimitOn(journal.Cushion.BucketId, May20.AddDays(-1)).ShouldBe(Pln(100m));
        state.LimitOn(journal.Cushion.BucketId, May20).ShouldBe(Pln(300m));
        state.LimitOn(journal.Cushion.BucketId, June1.AddDays(-1)).ShouldBe(Pln(300m));
        state.LimitOn(journal.Cushion.BucketId, June1).ShouldBeNull();
        state.LimitOn(journal.Holiday.BucketId, May20).ShouldBeNull();
        state.LimitsOf(journal.Cushion.BucketId).Select(point => point.From).ShouldBe([May10, May20, June1]);
    }

    [Fact]
    public void OfTwoChangesOnOneDay_TheLaterInReplayOrderWins_WhicheverWasWrittenFirst()
    {
        var lower = journal.Limit(journal.Cushion, 100m, May10);
        var higher = journal.Limit(journal.Cushion, 200m, May10);

        journal.Replay(higher, lower).LimitOn(journal.Cushion.BucketId, May10).ShouldBe(Pln(200m));

        var first = journal.Limit(journal.Holiday, 200m, May10);
        var second = journal.Limit(journal.Holiday, 100m, May10);
        journal.Replay(second, first).LimitOn(journal.Holiday.BucketId, May10).ShouldBe(Pln(100m));
    }

    [Fact]
    public void AReversedLimitChange_CountsAsIfItNeverHappened()
    {
        var limit = journal.Limit(journal.Cushion, 100m, May10);
        var deposit = journal.Deposit(journal.Cushion, 150m, May20);

        var state = journal.Replay(limit, deposit, journal.Reverse(limit));

        state.LimitOn(journal.Cushion.BucketId, May20).ShouldBeNull();
        state.LimitBreaches.ShouldBeEmpty();
    }

    [Fact]
    public void ADepositAboveTheLimitOfItsDate_Breaches_AndOneUpToItDoesNot()
    {
        var upTo = journal.Deposit(journal.Cushion, 100m, May10);
        var above = journal.Deposit(journal.Cushion, 0.01m, May20);

        var state = journal.Replay(journal.Limit(journal.Cushion, 100m, May10), upTo, above);

        state.LimitBreaches.ShouldBe([new LimitBreach(above.EntryId, journal.Cushion.BucketId, May20)]);
    }

    [Fact]
    public void ARaiseOnTheDayOfADeposit_CountsForTheWholeDay_WhateverTheOrder()
    {
        var deposit = journal.Deposit(journal.Cushion, 150m, May20);
        var raise = journal.Limit(journal.Cushion, 200m, May20);

        journal.Replay(journal.Limit(journal.Cushion, 100m, May10), deposit, raise).LimitBreaches.ShouldBeEmpty();

        var raiseFirst = journal.Limit(journal.Holiday, 200m, May20);
        var depositAfter = journal.Deposit(journal.Holiday, 150m, May20);
        journal.Replay(journal.Limit(journal.Holiday, 100m, May10), depositAfter, raiseFirst).LimitBreaches.ShouldBeEmpty();
    }

    [Fact]
    public void ALimitLoweredLater_DoesNotMakeAnEarlierDepositBreach_ButALimitSetEarlierOnItsDayDoes()
    {
        var deposit = journal.Deposit(journal.Cushion, 150m, May10);
        journal.Replay(deposit, journal.Limit(journal.Cushion, 100m, May20)).LimitBreaches.ShouldBeEmpty();

        var sameDay = journal.Deposit(journal.Holiday, 150m, May10);
        journal.Replay(sameDay, journal.Limit(journal.Holiday, 100m, May10)).LimitBreaches
            .ShouldBe([new LimitBreach(sameDay.EntryId, journal.Holiday.BucketId, May10)]);
    }

    [Fact]
    public void ATransferIn_IsCheckedWithWhatArrives_AndItsSourceIsNot()
    {
        var opening = journal.Opening(journal.Euro, 1000m, May10);
        var transfer = journal.Move(journal.Euro, journal.Cushion, 100m, 430m, May20);

        journal.Replay(opening, journal.Limit(journal.Cushion, 430m, May10), journal.Limit(journal.Euro, 1m, May10), transfer)
            .LimitBreaches.ShouldBeEmpty();

        var tooMuch = journal.Move(journal.Euro, journal.Cushion, 100m, 430.01m, May20);
        journal.Replay(opening, journal.Limit(journal.Cushion, 430m, May10), tooMuch).LimitBreaches
            .ShouldBe([new LimitBreach(tooMuch.EntryId, journal.Cushion.BucketId, May20)]);
    }

    [Fact]
    public void ABorrowIntoABucket_IsChecked_ButItsLenderAndABorrowToTheOutsideAreNot()
    {
        var opening = journal.Opening(journal.Cushion, 500m, May10);
        var into = journal.Borrow(journal.Cushion, 200m, journal.Holiday, May20);

        journal.Replay(opening, journal.Limit(journal.Holiday, 100m, May10), into).LimitBreaches
            .ShouldBe([new LimitBreach(into.EntryId, journal.Holiday.BucketId, May20)]);

        var outside = journal.Borrow(journal.Cushion, 200m, null, May20);
        journal.Replay(opening, journal.Limit(journal.Cushion, 1m, May10), outside).LimitBreaches.ShouldBeEmpty();
    }

    [Fact]
    public void OpeningBalancesAdjustmentsAndSpends_AreNeverChecked()
    {
        var state = journal.Replay(
            journal.Limit(journal.Cushion, 100m, May10),
            journal.Opening(journal.Cushion, 500m, May10),
            journal.Adjust(journal.Cushion, 50m, AdjustmentDirection.Increase, May20),
            journal.Spend(journal.Cushion, 10m, May20));

        state.LimitBreaches.ShouldBeEmpty();
        state.BalanceOf(journal.Cushion.BucketId).NetContributed.ShouldBe(Pln(540m));
    }

    [Fact]
    public void ARepaymentIntoAFullLender_IsNoBreach_BecauseItLeavesNetContributedUnchanged()
    {
        var opening = journal.Opening(journal.Cushion, 500m, May10);
        var borrow = journal.Borrow(journal.Cushion, 200m, null, May10);
        var repayment = journal.Repay(borrow, 200m, null, May20);

        var state = journal.Replay(opening, journal.Limit(journal.Cushion, 500m, May10), borrow, repayment);

        state.LimitBreaches.ShouldBeEmpty();
        state.BalanceOf(journal.Cushion.BucketId).NetContributed.ShouldBe(Pln(500m));
        state.BalanceOf(journal.Cushion.BucketId).Available.ShouldBe(Pln(500m));
    }

    [Fact]
    public void TheLimit_IsComparedWithNetContributed_NotWithAvailable()
    {
        var opening = journal.Opening(journal.Cushion, 400m, May10);
        var lent = journal.Borrow(journal.Cushion, 300m, null, May10);
        var deposit = journal.Deposit(journal.Cushion, 200m, May20);

        var state = journal.Replay(opening, lent, journal.Limit(journal.Cushion, 500m, May10), deposit);

        state.BalanceOf(journal.Cushion.BucketId).Available.ShouldBe(Pln(300m));
        state.LimitBreaches.ShouldBe([new LimitBreach(deposit.EntryId, journal.Cushion.BucketId, May20)]);
    }

    [Fact]
    public void AnInvestmentBucket_HasALimitToo()
    {
        var deposit = journal.Deposit(journal.Shares, 101m, May20);

        journal.Replay(journal.Limit(journal.Shares, 100m, May10), deposit).LimitBreaches
            .ShouldBe([new LimitBreach(deposit.EntryId, journal.Shares.BucketId, May20)]);
    }

    [Fact]
    public void AReversedDeposit_IsNotChecked_AndLaterDepositsAreJudgedWithoutIt()
    {
        var first = journal.Deposit(journal.Cushion, 100m, May10);
        var second = journal.Deposit(journal.Cushion, 100m, May20);

        var state = journal.Replay(journal.Limit(journal.Cushion, 100m, May10), first, second, journal.Reverse(first));

        state.LimitBreaches.ShouldBeEmpty();
    }

    [Fact]
    public void EveryCheckedEntryAboveItsLimit_IsReported_InReplayOrder()
    {
        var first = journal.Deposit(journal.Cushion, 150m, May10);
        var second = journal.Deposit(journal.Cushion, 10m, May20);
        var spend = journal.Spend(journal.Cushion, 100m, June1);
        var third = journal.Deposit(journal.Cushion, 10m, June1);

        var state = journal.Replay(journal.Limit(journal.Cushion, 100m, May10), third, spend, second, first);

        state.LimitBreaches.Select(breach => breach.EntryId).ShouldBe([first.EntryId, second.EntryId]);
    }
}
