using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using static FinTrack.Budget.Domain.Tests.State.PlanJournal;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>
/// Month-end checkpoints from one replay (plan 2 C6, step 6): every month in the range has a point; a past month's day is its last,
/// the current month's is today, and the state's <c>Today</c> is that day; a month without entries repeats the previous state and a
/// month before the first entry is empty; reversals are resolved over the whole journal, as in <see cref="BudgetState.Replay"/>
/// ("as known today"); the replay stops after the end of the last month. Today is 15 March 2026 unless a test says otherwise.
/// </summary>
public class MonthEndTests
{
    private readonly PlanJournal journal = new(new DateOnly(2026, 3, 15));

    private IReadOnlyList<MonthEnd> Ends(IEnumerable<JournalEntry> entries, YearMonth from, YearMonth to) =>
        BudgetState.ReplayMonthEnds([journal.Cushion, journal.Holiday], entries, journal.Today, from, to);

    // The offset of a date from today, as the builders take it.
    private int Days(int year, int month, int day) => new DateOnly(year, month, day).DayNumber - journal.Today.DayNumber;

    private Money Cushion(MonthEnd end) => end.State.BalanceOf(journal.Cushion.BucketId).NetContributed;

    [Fact]
    public void EveryMonthInTheRange_HasAPoint_OldestFirst_WithItsLastDay_AndTheCurrentMonthsIsToday()
    {
        var ends = Ends([], Month(2025, 11), Month(2026, 3));

        ends.Select(end => (end.Month, end.Day)).ShouldBe(
        [
            (Month(2025, 11), new DateOnly(2025, 11, 30)),
            (Month(2025, 12), new DateOnly(2025, 12, 31)),
            (Month(2026, 1), new DateOnly(2026, 1, 31)),
            (Month(2026, 2), new DateOnly(2026, 2, 28)),
            (Month(2026, 3), new DateOnly(2026, 3, 15)),
        ]);
    }

    [Fact]
    public void ALeapFebruary_EndsOnThe29th()
    {
        var ends = Ends([], Month(2024, 2), Month(2024, 3));

        ends.Select(end => end.Day).ShouldBe([new DateOnly(2024, 2, 29), new DateOnly(2024, 3, 31)]);
    }

    [Fact]
    public void EachStatesToday_IsItsPointsDay_SoItsCurrentMonthIsThePointsMonth()
    {
        var ends = Ends([], Month(2026, 1), Month(2026, 3));

        ends.ShouldAllBe(end => end.State.Today == end.Day);
        ends.ShouldAllBe(end => end.State.CurrentMonth == end.Month);
    }

    [Fact]
    public void AnEntryOnTheLastDayOfAMonth_CountsAtThatMonthEnd_OneOnTheFirstDayOfTheNextDoesNot()
    {
        var onLastDay = journal.Pay(journal.Cushion, 100m, null, Days(2026, 1, 31));
        var onFirstDay = journal.Pay(journal.Cushion, 50m, null, Days(2026, 2, 1));

        var ends = Ends([onFirstDay, onLastDay], Month(2026, 1), Month(2026, 3));

        ends.Select(Cushion).ShouldBe([Pln(100m), Pln(150m), Pln(150m)]);
    }

    [Fact]
    public void AMonthWithoutEntries_RepeatsThePreviousState_WithItsOwnDay()
    {
        var ends = Ends([journal.Pay(journal.Cushion, 100m, null, Days(2026, 1, 10))], Month(2026, 1), Month(2026, 3));

        ends.Select(Cushion).ShouldBe([Pln(100m), Pln(100m), Pln(100m)]);
        ends.Select(end => end.State.Today).ShouldBe([new DateOnly(2026, 1, 31), new DateOnly(2026, 2, 28), new DateOnly(2026, 3, 15)]);
    }

    [Fact]
    public void MonthsBeforeTheFirstEntry_HaveTheEmptyState()
    {
        var plan = journal.Create(journal.Cushion, 100m, Month(2026, 2), day: Days(2026, 2, 3));
        var ends = Ends([journal.Pay(journal.Cushion, 100m, plan, Days(2026, 2, 10)), plan], Month(2025, 12), Month(2026, 2));

        ends[0].State.Balances.ShouldAllBe(balance => balance.NetContributed.Amount == 0m && balance.Deposited.Amount == 0m);
        ends[0].State.Plans.ShouldBeEmpty();
        ends[1].State.Plans.ShouldBeEmpty();
        ends[2].State.Plans.ShouldHaveSingleItem().Contributed.ShouldBe(Pln(100m));
        ends[0].State.FirstOverdraft.ShouldBeNull();
    }

    [Fact]
    public void AReversalDatedAfterAMonthEnd_LeavesOutTheEntryDatedBeforeIt()
    {
        var deposit = journal.Pay(journal.Cushion, 100m, null, Days(2026, 1, 10));
        var other = journal.Pay(journal.Cushion, 30m, null, Days(2026, 1, 12));
        var reversal = journal.Reverse(deposit);

        var ends = Ends([deposit, other, reversal], Month(2026, 1), Month(2026, 3));

        reversal.OccurredOn.ShouldBe(new DateOnly(2026, 3, 15));
        ends.Select(Cushion).ShouldBe([Pln(30m), Pln(30m), Pln(30m)]);
    }

    [Fact]
    public void AnEntryAfterTheEndOfTheLastMonth_IsNeverApplied()
    {
        var stranger = Bucket.Create(BucketId.From(Guid.CreateVersion7()), Owner, "Elsewhere", Currency.Pln, BucketKind.Savings, null, []).Value;
        var later = Deposit.Create(JournalEntryId.From(Guid.CreateVersion7()), Owner, stranger.BucketId, Pln(5m), new DateOnly(2026, 3, 1), journal.Today, EntryInfo.None, FakeClock.DefaultStart).Value;
        // The replay stops after February, so the entry for an unknown bucket (a bug when applied) is never reached.
        Ends([later], Month(2026, 1), Month(2026, 2)).Count.ShouldBe(2);
        Should.Throw<InvalidOperationException>(() => Ends([later], Month(2026, 1), Month(2026, 3)));
    }

    [Fact]
    public void AnEntryDatedAfterToday_IsLeftOutOfTheCurrentPoint()
    {
        // Dated 16 March in a journal whose today is the 20th (the entry's own rule refuses a future date); replayed for the 15th.
        var tomorrow = Deposit.Create(JournalEntryId.From(Guid.CreateVersion7()), Owner, journal.Cushion.BucketId, Pln(40m), new DateOnly(2026, 3, 16), new DateOnly(2026, 3, 20), EntryInfo.None, FakeClock.DefaultStart).Value;
        var today = journal.Pay(journal.Cushion, 10m, null, 0);

        Ends([tomorrow, today], Month(2026, 3), Month(2026, 3)).Single().State.BalanceOf(journal.Cushion.BucketId).NetContributed.ShouldBe(Pln(10m));
    }

    [Fact]
    public void OneMonth_IsOnePoint()
    {
        Ends([], Month(2026, 3), Month(2026, 3)).ShouldHaveSingleItem().Day.ShouldBe(journal.Today);
        Ends([], Month(2026, 1), Month(2026, 1)).ShouldHaveSingleItem().Day.ShouldBe(new DateOnly(2026, 1, 31));
    }

    [Fact]
    public void TheLastPoint_IsTheStateOfAReplayForToday()
    {
        var plan = journal.Create(journal.Cushion, 500m, Month(2026, 2), day: Days(2026, 2, 3));
        var entries = new JournalEntry[] { plan, journal.Pay(journal.Cushion, 300m, plan, Days(2026, 2, 8)), journal.Pay(journal.Holiday, 20m, null, Days(2026, 3, 1)) };

        var last = Ends(entries, Month(2026, 1), Month(2026, 3))[^1].State;
        var replayed = journal.Replay(entries);

        last.Balances.ShouldBe(replayed.Balances);
        last.Today.ShouldBe(replayed.Today);
        last.StandingOf(last.Plans.Single()).DueNow.ShouldBe(replayed.StandingOf(replayed.Plans.Single()).DueNow);
    }

    [Fact]
    public void AFirstMonthAfterTheLast_IsABug()
    {
        var error = Should.Throw<ArgumentOutOfRangeException>(() => Ends([], Month(2026, 3), Month(2026, 2)));

        error.ParamName.ShouldBe("from");
    }

    [Fact]
    public void ALastMonthAfterTheMonthOfToday_IsABug()
    {
        var error = Should.Throw<ArgumentOutOfRangeException>(() => Ends([], Month(2026, 3), Month(2026, 4)));

        error.ParamName.ShouldBe("to");
    }

    [Fact]
    public void ANullBucketListOrJournal_IsABug()
    {
        Should.Throw<ArgumentNullException>(() => BudgetState.ReplayMonthEnds(null!, [], journal.Today, Month(2026, 3), Month(2026, 3)));
        Should.Throw<ArgumentNullException>(() => BudgetState.ReplayMonthEnds([journal.Cushion], null!, journal.Today, Month(2026, 3), Month(2026, 3)));
    }
}
