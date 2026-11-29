using CsCheck;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Shared.Kernel.Monetary;
using static FinTrack.Budget.Domain.Tests.State.LimitJournal;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>
/// The day a bucket reached its limit (attention kind <c>LimitReached</c>, plan 1b B19, step 13): the first day from which, at the
/// end of every day through today, <c>NetContributed</c> has been at or above the limit in force that day; <c>null</c> when it is not
/// at its limit today. Examples, then a property against an independent day walk. Today is 15 June 2026. Invented numbers only.
/// </summary>
public class LimitReachedTests
{
    private static readonly DateOnly[] Todays = [new(2026, 6, 1), new(2026, 6, 15), new(2026, 6, 30)];

    private readonly LimitJournal journal = new(new DateOnly(2026, 6, 15));

    [Fact]
    public void ABucketWithoutALimit_HasNotReachedOne()
    {
        var state = journal.Replay(journal.Deposit(journal.Cushion, 500m, new DateOnly(2026, 3, 10)));

        state.LimitReachedSince(journal.Cushion.BucketId).ShouldBeNull();
    }

    [Fact]
    public void ADepositThatFillsTheBucket_ReachesTheLimitOnItsDay()
    {
        var state = journal.Replay(
            journal.Limit(journal.Cushion, 500m, new DateOnly(2026, 3, 1)),
            journal.Deposit(journal.Cushion, 300m, new DateOnly(2026, 3, 10)),
            journal.Deposit(journal.Cushion, 200m, new DateOnly(2026, 4, 5)));

        state.LimitReachedSince(journal.Cushion.BucketId).ShouldBe(new DateOnly(2026, 4, 5));
        state.LimitReachedSince(journal.Holiday.BucketId).ShouldBeNull();
    }

    [Fact]
    public void FallingBelowTheLimit_LosesIt_AndFillingAgain_RegainsItOnThatDay()
    {
        var limit = journal.Limit(journal.Cushion, 500m, new DateOnly(2026, 3, 1));
        var full = journal.Deposit(journal.Cushion, 500m, new DateOnly(2026, 3, 10));
        var spend = journal.Spend(journal.Cushion, 50m, new DateOnly(2026, 5, 2));
        var refill = journal.Deposit(journal.Cushion, 50m, new DateOnly(2026, 5, 20));

        journal.Replay(limit, full, spend).LimitReachedSince(journal.Cushion.BucketId).ShouldBeNull();
        journal.Replay(limit, full, spend, refill).LimitReachedSince(journal.Cushion.BucketId).ShouldBe(new DateOnly(2026, 5, 20));
        journal.Replay(limit, full, spend, refill, journal.Reverse(spend)).LimitReachedSince(journal.Cushion.BucketId).ShouldBe(new DateOnly(2026, 3, 10));
    }

    [Fact]
    public void ASpendAndARefillOnOneDay_DoNotBreakTheRun()
    {
        var state = journal.Replay(
            journal.Limit(journal.Cushion, 500m, new DateOnly(2026, 3, 1)),
            journal.Deposit(journal.Cushion, 500m, new DateOnly(2026, 3, 10)),
            journal.Spend(journal.Cushion, 50m, new DateOnly(2026, 5, 2)),
            journal.Deposit(journal.Cushion, 50m, new DateOnly(2026, 5, 2)));

        state.LimitReachedSince(journal.Cushion.BucketId).ShouldBe(new DateOnly(2026, 3, 10));
    }

    [Fact]
    public void ALimitRaisedAboveWhatTheBucketHolds_OrRemoved_IsNoLongerReached()
    {
        var limit = journal.Limit(journal.Cushion, 500m, new DateOnly(2026, 3, 1));
        var full = journal.Deposit(journal.Cushion, 500m, new DateOnly(2026, 3, 10));

        journal.Replay(limit, full, journal.Limit(journal.Cushion, 600m, new DateOnly(2026, 5, 25))).LimitReachedSince(journal.Cushion.BucketId).ShouldBeNull();
        journal.Replay(limit, full, journal.Limit(journal.Cushion, null, new DateOnly(2026, 5, 25))).LimitReachedSince(journal.Cushion.BucketId).ShouldBeNull();
    }

    [Fact]
    public void ALimitLoweredToWhatTheBucketHolds_IsReachedOnTheDayOfTheChange_ForTheWholeDay()
    {
        var state = journal.Replay(
            journal.Deposit(journal.Cushion, 400m, new DateOnly(2026, 3, 10)),
            journal.Limit(journal.Cushion, 500m, new DateOnly(2026, 3, 1)),
            journal.Deposit(journal.Cushion, 20m, new DateOnly(2026, 4, 1)),
            journal.Limit(journal.Cushion, 400m, new DateOnly(2026, 4, 1)));

        state.LimitReachedSince(journal.Cushion.BucketId).ShouldBe(new DateOnly(2026, 4, 1));
    }

    [Fact]
    public void ALimitRaisedThatTheBucketStillMeets_KeepsTheRun()
    {
        var state = journal.Replay(
            journal.Limit(journal.Cushion, 300m, new DateOnly(2026, 3, 1)),
            journal.Deposit(journal.Cushion, 500m, new DateOnly(2026, 3, 10)),
            journal.Limit(journal.Cushion, 500m, new DateOnly(2026, 4, 1)));

        state.LimitReachedSince(journal.Cushion.BucketId).ShouldBe(new DateOnly(2026, 3, 10));
    }

    [Fact]
    public void ChangesDatedAfterToday_AreIgnored()
    {
        var limits = new[] { new LimitPoint(new DateOnly(2026, 3, 1), Pln(500m)), new LimitPoint(new DateOnly(2026, 6, 20), Pln(900m)) };
        var net = new[] { new NetContributedPoint(new DateOnly(2026, 3, 10), Pln(500m)), new NetContributedPoint(new DateOnly(2026, 6, 18), Pln(100m)) };

        LimitHistory.ReachedSince(limits, net, new DateOnly(2026, 6, 15), Currency.Pln).ShouldBe(new DateOnly(2026, 3, 10));
        LimitHistory.ReachedSince(limits, net, new DateOnly(2026, 6, 18), Currency.Pln).ShouldBeNull();
    }

    [Fact]
    public void ALimitSetAtWhatTheBucketAlreadyHolds_IsReachedFromItsDay_NotFromTheEarlierDeposit()
    {
        var state = journal.Replay(
            journal.Deposit(journal.Cushion, 400m, new DateOnly(2026, 1, 10)),
            journal.Limit(journal.Cushion, 400m, new DateOnly(2026, 2, 1)));

        state.LimitReachedSince(journal.Cushion.BucketId).ShouldBe(new DateOnly(2026, 2, 1));
        state.NetContributedOf(journal.Holiday.BucketId).ShouldBeEmpty();
    }

    [Fact]
    public void TheStateExposes_TheBucketsNetContributedHistory()
    {
        var state = journal.Replay(
            journal.Deposit(journal.Cushion, 400m, new DateOnly(2026, 3, 10)),
            journal.Spend(journal.Cushion, 100m, new DateOnly(2026, 4, 2)));

        state.NetContributedOf(journal.Cushion.BucketId).ShouldBe(
            [new NetContributedPoint(new DateOnly(2026, 3, 10), Pln(400m)), new NetContributedPoint(new DateOnly(2026, 4, 2), Pln(300m))]);
    }

    [Fact]
    public void ReachedSince_MatchesAnIndependentDayWalk() =>
        Gen.Select(Gen.Int[0, 2], Gen.Select(Gen.Int[0, 5], Gen.Int[1, 300], Gen.Int[0, 120], Gen.Int[0, 6]).Array[0, 25])
            .Sample((todayIndex, steps) =>
            {
                var history = new LimitJournal(Todays[todayIndex]);
                var entries = new List<JournalEntry>();
                foreach (var (kind, amount, daysBack, limit) in steps)
                {
                    var on = history.Today.AddDays(-daysBack);
                    JournalEntry? entry = kind switch
                    {
                        0 or 1 => history.Deposit(history.Cushion, amount, on),
                        2 => history.Spend(history.Cushion, amount, on),
                        3 => history.Limit(history.Cushion, limit == 0 ? null : limit * 100m, on),
                        4 => history.Move(history.Cushion, history.Holiday, amount, amount, on),
                        _ => entries.Count == 0 || entries[amount % entries.Count] is Reversal ? null : history.Reverse(entries[amount % entries.Count]),
                    };

                    if (entry is null || (entry is Reversal reversal && entries.OfType<Reversal>().Any(earlier => earlier.ReversedEntryId == reversal.ReversedEntryId)))
                    {
                        continue;
                    }

                    entries.Add(entry);
                }

                var actual = history.Replay([.. entries]).LimitReachedSince(history.Cushion.BucketId);
                return actual == IndependentSince(entries, history.Cushion.BucketId, history.Today);
            });

    // The walk: every day from the first entry through today, NetContributed and the limit at the end of the day recomputed from the
    // effective entries dated on or before it; the run of days at the limit that lasts through today.
    private static DateOnly? IndependentSince(List<JournalEntry> entries, BucketId bucket, DateOnly today)
    {
        var reversed = entries.OfType<Reversal>().Select(reversal => reversal.ReversedEntryId.Value).ToHashSet();
        var effective = entries.Where(entry => entry is not Reversal && !reversed.Contains(entry.Id)).ToList();
        if (effective.Count == 0)
        {
            return null;
        }

        DateOnly? run = null;
        for (var day = effective.Min(entry => entry.OccurredOn); day <= today; day = day.AddDays(1))
        {
            var upToDay = effective.Where(entry => entry.OccurredOn <= day).OrderBy(entry => entry.OccurredOn).ThenBy(entry => entry.RecordedAt).ToList();
            var net = upToDay.Sum(entry => entry switch
            {
                Deposit deposit when deposit.BucketId == bucket => deposit.Amount.Amount,
                Spend spend when spend.BucketId == bucket => -spend.Amount.Amount,
                Transfer transfer when transfer.FromBucketId == bucket => -transfer.FromAmount.Amount,
                _ => 0m,
            });
            var limit = upToDay.OfType<LimitChanged>().LastOrDefault(changed => changed.BucketId == bucket)?.Limit?.Amount;
            var atLimit = limit is { } value && net >= value;
            run = atLimit ? run ?? day : null;
        }

        return run;
    }
}
