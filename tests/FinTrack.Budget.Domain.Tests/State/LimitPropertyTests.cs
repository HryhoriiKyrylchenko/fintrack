using CsCheck;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>
/// Property-based tests of limits (plan 1b B8, B12) against an independent walk: <see cref="BudgetState.LimitBreaches"/> are exactly
/// the checked entries that left <c>NetContributed</c> above the limit of their date; each month's capped accruals are the room shared
/// in creation order and never exceed it; and a limit change dated today never changes an earlier month. Each sample builds its own
/// journal, so the parallel runs share nothing.
/// </summary>
public class LimitPropertyTests
{
    private static readonly DateOnly[] Todays = [new(2026, 6, 1), new(2026, 6, 15), new(2026, 6, 30)];

    // One step of a random history: its kind, two bucket choices, an amount, a day (counted back from today) and a choice for the
    // limit (0 removes it).
    private static readonly Gen<(int Kind, int First, int Second, int Amount, int DaysBack, int Limit)> Steps =
        Gen.Select(Gen.Int[0, 9], Gen.Int[0, 1], Gen.Int[0, 2], Gen.Int[1, 300], Gen.Int[0, 160], Gen.Int[0, 6]);

    [Fact]
    public void LimitBreaches_AreExactlyTheCheckedEntriesAboveTheLimitOfTheirDate() =>
        Gen.Select(Gen.Int[0, 2], Steps.Array[0, 40]).Sample((todayIndex, steps) =>
        {
            var journal = new LimitJournal(Todays[todayIndex]);
            var entries = Build(journal, steps, withPlans: false);

            var actual = journal.Replay([.. entries]).LimitBreaches.Select(breach => breach.EntryId.Value).ToList();
            var expected = ExpectedBreaches(journal, entries);
            return actual.SequenceEqual(expected);
        });

    [Fact]
    public void CappedAccruals_ShareTheRoomInCreationOrder_AndNeverExceedIt() =>
        Gen.Select(Gen.Int[0, 2], Steps.Array[0, 30], Gen.Select(Gen.Int[1, 100], Gen.Int[-8, 1], Gen.Int[0, 12]).Array[1, 3])
            .Sample((todayIndex, steps, plans) =>
            {
                var journal = new LimitJournal(Todays[todayIndex]);
                var current = YearMonth.FromDate(journal.Today);
                var created = plans
                    .Select(plan => journal.Plan(journal.Cushion, plan.Item1, current.AddMonths(plan.Item2), plan.Item3 == 0 ? null : current.AddMonths(plan.Item2 + plan.Item3 - 1)))
                    .ToList();
                var entries = Build(journal, steps, withPlans: false);
                var state = journal.Replay([.. created, .. entries]);
                var effective = Effective(entries);

                for (var month = current.AddMonths(-9); month <= current.AddMonths(2); month = month.Next())
                {
                    var room = Room(effective, journal.Cushion, month);
                    var taken = 0m;
                    var earlier = 0m;
                    foreach (var plan in created)
                    {
                        var uncapped = month >= plan.ValidFrom && !(month > plan.ValidTo) ? plan.Amount.Amount : 0m;
                        var expected = room is not { } free ? uncapped : Math.Min(uncapped, Math.Max(0m, free - earlier));
                        var actual = PlanSchedule.Accrual(state.FindPlan(plan.PlanId)!, month).Amount;
                        if (actual != expected)
                        {
                            return false;
                        }

                        earlier += uncapped;
                        taken += actual;
                    }

                    if (room is { } limitRoom && taken > limitRoom)
                    {
                        return false;
                    }
                }

                return true;
            });

    [Fact]
    public void ALimitChangeDatedToday_NeverChangesAnEarlierMonth() =>
        Gen.Select(Gen.Int[0, 2], Steps.Array[0, 30], Gen.Int[0, 1], Gen.Int[0, 400]).Sample((todayIndex, steps, bucket, limit) =>
        {
            var journal = new LimitJournal(Todays[todayIndex]);
            var entries = Build(journal, steps, withPlans: true);
            var before = journal.Replay([.. entries]);
            var target = bucket == 0 ? journal.Cushion : journal.Holiday;
            var after = journal.Replay([.. entries, journal.Limit(target, limit == 0 ? null : limit, journal.Today)]);

            return before.FirstPastPeriodChange(after) is null;
        });

    // A random history on Cushion and Holiday: money entries of every kind, limit changes (some removing the limit), reversals of
    // earlier entries and, when asked, plans on both buckets.
    private static List<JournalEntry> Build(LimitJournal journal, (int Kind, int First, int Second, int Amount, int DaysBack, int Limit)[] steps, bool withPlans)
    {
        var entries = new List<JournalEntry>();
        var borrows = new List<Borrow>();
        var current = YearMonth.FromDate(journal.Today);
        foreach (var (kind, first, second, amount, daysBack, limit) in steps)
        {
            var bucket = first == 0 ? journal.Cushion : journal.Holiday;
            var other = first == 0 ? journal.Holiday : journal.Cushion;
            var on = journal.Today.AddDays(-daysBack);
            JournalEntry? entry = kind switch
            {
                0 => journal.Deposit(bucket, amount, on),
                1 => journal.Opening(bucket, amount, on),
                2 => journal.Spend(bucket, amount, on),
                3 => journal.Adjust(bucket, amount, second == 0 ? AdjustmentDirection.Decrease : AdjustmentDirection.Increase, on),
                4 => journal.Move(bucket, other, amount, amount, on),
                5 => journal.Borrow(bucket, amount, second == 0 ? null : other, on),
                6 => borrows.Count == 0 ? null : journal.Repay(borrows[amount % borrows.Count], amount, second == 0 ? null : other, on),
                7 => journal.Limit(bucket, limit == 0 ? null : limit * 100m, on),
                8 => entries.Count == 0 || entries[amount % entries.Count] is Reversal ? null : journal.Reverse(entries[amount % entries.Count]),
                _ => withPlans ? journal.Plan(bucket, amount, current.AddMonths(-(daysBack % 7)), second == 0 ? null : current.AddMonths(limit - (daysBack % 7))) : journal.Deposit(bucket, amount, on),
            };

            if (entry is null || (entry is Reversal reversal && entries.OfType<Reversal>().Any(earlier => earlier.ReversedEntryId == reversal.ReversedEntryId)))
            {
                continue;
            }

            entries.Add(entry);
            if (entry is Borrow borrow)
            {
                borrows.Add(borrow);
            }
        }

        return entries;
    }

    // The effective entries in replay order (dates first; the builder records each entry later than the one before).
    private static List<JournalEntry> Effective(List<JournalEntry> entries)
    {
        var reversed = entries.OfType<Reversal>().Select(reversal => reversal.ReversedEntryId.Value).ToHashSet();
        return [.. entries.Where(entry => entry is not Reversal && !reversed.Contains(entry.Id)).OrderBy(entry => entry.OccurredOn).ThenBy(entry => entry.RecordedAt)];
    }

    // An independent walk: NetContributed per bucket after each checked entry, compared with the last limit change dated on or before.
    private static List<Guid> ExpectedBreaches(LimitJournal journal, List<JournalEntry> entries)
    {
        var effective = Effective(entries);
        var net = new Dictionary<BucketId, decimal> { [journal.Cushion.BucketId] = 0m, [journal.Holiday.BucketId] = 0m };
        var checks = new List<(Guid Id, BucketId Bucket, DateOnly On, decimal Net)>();
        foreach (var entry in effective)
        {
            switch (entry)
            {
                case Deposit deposit:
                    net[deposit.BucketId] += deposit.Amount.Amount;
                    checks.Add((deposit.Id, deposit.BucketId, deposit.OccurredOn, net[deposit.BucketId]));
                    break;
                case Transfer transfer:
                    net[transfer.FromBucketId] -= transfer.FromAmount.Amount;
                    net[transfer.ToBucketId] += transfer.ToAmount.Amount;
                    checks.Add((transfer.Id, transfer.ToBucketId, transfer.OccurredOn, net[transfer.ToBucketId]));
                    break;
                case Borrow { ToBucketId: { } into } borrow:
                    net[into] += borrow.Principal.Amount;
                    checks.Add((borrow.Id, into, borrow.OccurredOn, net[into]));
                    break;
                default:
                    Walk(net, entry);
                    break;
            }
        }

        return [.. checks.Where(check => LimitOn(effective, check.Bucket, check.On) is { } limit && check.Net > limit).Select(check => check.Id)];
    }

    // The unchecked changes of NetContributed.
    private static void Walk(Dictionary<BucketId, decimal> net, JournalEntry entry)
    {
        switch (entry)
        {
            case OpeningBalance opening:
                net[opening.BucketId] += opening.Amount.Amount;
                break;
            case Spend spend:
                net[spend.BucketId] -= spend.Amount.Amount;
                break;
            case Adjustment adjustment:
                net[adjustment.BucketId] += adjustment.Direction == AdjustmentDirection.Increase ? adjustment.Amount.Amount : -adjustment.Amount.Amount;
                break;
            case Repayment { FromBucketId: { } source } repayment:
                net[source] -= repayment.Amount.Amount;
                break;
        }
    }

    private static decimal? LimitOn(List<JournalEntry> effective, BucketId bucket, DateOnly day) =>
        effective.OfType<LimitChanged>().LastOrDefault(changed => changed.BucketId == bucket && changed.OccurredOn <= day) is { } found
            ? found.Limit?.Amount
            : null;

    // The room of a month: the limit on its first day minus NetContributed after every entry dated before that day; null without a limit.
    private static decimal? Room(List<JournalEntry> effective, Bucket bucket, YearMonth month)
    {
        if (LimitOn(effective, bucket.BucketId, month.FirstDay) is not { } limit)
        {
            return null;
        }

        var net = new Dictionary<BucketId, decimal>();
        foreach (var entry in effective.Where(entry => entry.OccurredOn < month.FirstDay))
        {
            foreach (var (changed, delta) in Deltas(entry))
            {
                net[changed] = net.GetValueOrDefault(changed) + delta;
            }
        }

        return Math.Max(0m, limit - net.GetValueOrDefault(bucket.BucketId));
    }

    private static IEnumerable<(BucketId Bucket, decimal Delta)> Deltas(JournalEntry entry) => entry switch
    {
        Deposit deposit => [(deposit.BucketId, deposit.Amount.Amount)],
        OpeningBalance opening => [(opening.BucketId, opening.Amount.Amount)],
        Spend spend => [(spend.BucketId, -spend.Amount.Amount)],
        Adjustment adjustment => [(adjustment.BucketId, adjustment.Direction == AdjustmentDirection.Increase ? adjustment.Amount.Amount : -adjustment.Amount.Amount)],
        Transfer transfer => [(transfer.FromBucketId, -transfer.FromAmount.Amount), (transfer.ToBucketId, transfer.ToAmount.Amount)],
        Borrow { ToBucketId: { } into } borrow => [(into, borrow.Principal.Amount)],
        Repayment { FromBucketId: { } source } repayment => [(source, -repayment.Amount.Amount)],
        _ => [],
    };
}
