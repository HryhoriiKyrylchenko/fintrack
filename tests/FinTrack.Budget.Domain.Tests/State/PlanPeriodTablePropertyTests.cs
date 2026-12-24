using CsCheck;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>
/// Property-based tests of a plan's period table (plan 1b B19, step 13) against an independent month walk written here: the months
/// listed, what each accrued and settled, the part waivers settled (credit in replay order, oldest month first) and each month's state;
/// that the rows through the current month agree with the standing; that a waiver never settles its own month or a later one (B11);
/// and, under a limit, that the rows follow the capped accrual.
/// </summary>
public class PlanPeriodTablePropertyTests
{
    private static readonly YearMonth Current = new(2026, 3);

    // A plan from 24 months back to 3 ahead, with 1 to 24 months or no end, up to three later versions, up to three pauses that do
    // not overlap (each of either mode, the last possibly open), contributions and up to four waivers dated in earlier months or now.
    private static readonly Gen<Plan> Plans =
        Gen.Select(
            Gen.Int[-24, 3],
            Gen.OneOf(Gen.Int[1, 24].Select(months => (int?)months), Gen.Const((int?)null)),
            Gen.Select(Gen.Int[0, 30], Gen.Int[1, 300]).Array[0, 3],
            Gen.Select(Gen.Int[0, 6], Gen.Int[1, 5], Gen.Bool).Array[0, 3],
            Gen.Bool,
            Gen.Int[0, 2000],
            Gen.Select(Gen.Int[-24, 0], Gen.Int[1, 300], Gen.Int[0, 800]).Array[0, 4])
        .Select((start, months, versions, pauses, openLast, paidLast, waivers) =>
        {
            var from = Current.AddMonths(start);
            var built = new List<PlanPause>();
            var next = from.AddMonths(-2);
            for (var index = 0; index < pauses.Length; index++)
            {
                var (gap, length, shift) = pauses[index];
                var pauseFrom = next.AddMonths(gap);
                YearMonth? to = openLast && index == pauses.Length - 1 ? null : pauseFrom.AddMonths(length - 1);
                built.Add(new PlanPause(PauseId.From(Guid.CreateVersion7()), pauseFrom, to, shift ? PauseMode.Shift : PauseMode.Skip));
                next = (to ?? pauseFrom).AddMonths(1);
            }

            return new Plan(
                PlanId.From(Guid.CreateVersion7()),
                BucketId.From(Guid.CreateVersion7()),
                from,
                months is { } count ? from.AddMonths(count - 1) : null,
                new DateOnly(2024, 1, 1),
                [Version(from, 100m), .. versions.Select(version => Version(from.AddMonths(version.Item1), version.Item2))],
                Pln(paidLast + waivers.Sum(waiver => waiver.Item3)))
            {
                Pauses = built,
                Waivers = [.. InReplayOrder(waivers)],
            };
        });

    [Fact]
    public void TheTable_MatchesAnIndependentMonthWalk() =>
        Plans.Sample(plan =>
        {
            var expected = Walk(plan, Current).Rows;
            var actual = PlanSchedule.Periods(plan, Current);
            return actual.Select(row => (row.Month, row.Accrued.Amount, row.Settled.Amount, row.Waived.Amount, row.State))
                .SequenceEqual(expected);
        });

    [Fact]
    public void TheSettledSum_IsTheCreditUpToWhatTheListedMonthsAccrued_AndTheRowsThroughNowAgreeWithTheStanding() =>
        Plans.Sample(plan =>
        {
            var rows = PlanSchedule.Periods(plan, Current);
            var standing = PlanSchedule.Standing(plan, Current);
            var accrued = rows.Sum(row => row.Accrued.Amount);
            var throughNow = rows.Where(row => row.Month <= Current).ToList();
            var past = throughNow.Where(row => row.Month < Current).ToList();

            return rows.Sum(row => row.Settled.Amount) == Math.Min(standing.Credit.Amount, accrued)
                && rows.All(row => row.Settled <= row.Accrued && row.Waived <= row.Settled && row.Waived.Amount >= 0m)
                && throughNow.Sum(row => row.Accrued.Amount) == standing.Accrued.Amount
                && throughNow.Sum(row => (row.Accrued - row.Settled).Amount) == standing.DueNow.Amount
                && past.Sum(row => (row.Accrued - row.Settled).Amount) == standing.Shortfall.Amount
                && rows.Sum(row => row.Waived.Amount) <= standing.Waived.Amount;
        });

    [Fact]
    public void AWaiver_NeverSettlesItsOwnMonthOrALaterOne() =>
        Plans.Sample(plan =>
        {
            var rows = PlanSchedule.Periods(plan, Current);
            var effective = Walk(plan, Current).EffectiveWaivers;

            // The waivers are spent in their order; everything waiver i and the ones before it settled lies in months before its own.
            var spent = 0m;
            for (var index = 0; index < effective.Count; index++)
            {
                spent += effective[index];
                if (effective[index] > 0m && rows.Where(row => row.Month < plan.Waivers[index].Month).Sum(row => row.Waived.Amount) < spent)
                {
                    return false;
                }
            }

            return rows.Sum(row => row.Waived.Amount) == effective.Sum();
        });

    [Fact]
    public void UnderALimit_TheRowsFollowTheCappedAccrual_AndAMonthCappedToZeroIsCappedByLimit() =>
        Gen.Select(Gen.Int[1, 300].Array[1, 6], Gen.Int[1, 8], Gen.Int[0, 5], Gen.Int[0, 8], Gen.Int[0, 400])
            .Sample((deposits, limit, start, months, linked) =>
            {
                var journal = new LimitJournal(new DateOnly(2026, 6, 15));
                var current = YearMonth.FromDate(journal.Today);
                var from = current.AddMonths(-start);
                var plan = journal.Plan(journal.Cushion, 100m, from, months == 0 ? null : from.AddMonths(months - 1), from.FirstDay);
                var entries = new List<JournalEntry> { plan, journal.Limit(journal.Cushion, limit * 100m, new DateOnly(2025, 12, 1)) };
                entries.AddRange(deposits.Select((amount, index) => journal.Deposit(journal.Cushion, amount, new DateOnly(2026, 1, 1).AddDays(index * 30), index == 0 ? plan : null)));
                var found = journal.Replay([.. entries]).FindPlan(plan.PlanId)!;

                var rows = PlanSchedule.Periods(found, current);
                foreach (var row in rows)
                {
                    var inPlan = row.Month >= plan.ValidFrom && !(row.Month > plan.ValidTo);
                    var cappedToZero = inPlan && row.Month <= current && row.Accrued.Amount == 0m;
                    if (row.Accrued != PlanSchedule.Accrual(found, row.Month) || cappedToZero != (row.State == PlanPeriodState.CappedByLimit))
                    {
                        return false;
                    }
                }

                var credit = found.Contributed.Amount;
                return rows.Sum(row => row.Settled.Amount) == Math.Min(credit, rows.Sum(row => row.Accrued.Amount))
                    && rows.Count == (plan.ValidTo is { } end ? YearMonth.MonthsBetween(from, end) + 1 : YearMonth.MonthsBetween(from, current) + 1);
            });

    // Waivers as they replay: by month, each after the contributions that arrived before it.
    private static IEnumerable<PlanWaiver> InReplayOrder((int Month, int Amount, int PaidBefore)[] waivers)
    {
        var paid = 0;
        foreach (var (month, amount, paidBefore) in waivers.OrderBy(waiver => waiver.Month))
        {
            paid += paidBefore;
            yield return new PlanWaiver(Current.AddMonths(month), Pln(amount), Pln(paid));
        }
    }

    // The independent walk: the listed months with their accrual and pause, then the credit spent oldest month first, in the order it
    // arrived: the contributions before a waiver, the waiver's effective part, and so on, then the contributions after the last one.
    private static (List<(YearMonth Month, decimal Accrued, decimal Settled, decimal Waived, PlanPeriodState State)> Rows, List<decimal> EffectiveWaivers) Walk(Plan plan, YearMonth current)
    {
        var months = Months(plan, current);

        var effective = new List<decimal>();
        var credit = new Queue<(decimal Amount, bool IsWaiver)>();
        var paid = 0m;
        foreach (var waiver in plan.Waivers)
        {
            credit.Enqueue((waiver.ContributedBefore.Amount - paid, false));
            paid = waiver.ContributedBefore.Amount;

            var before = months.Where(month => month.Month < waiver.Month).Sum(month => month.Accrued);
            var room = Math.Max(0m, before - paid - effective.Sum());
            effective.Add(Math.Min(waiver.Amount.Amount, room));
            credit.Enqueue((effective[^1], true));
        }

        credit.Enqueue((plan.Contributed.Amount - paid, false));

        var piece = (Amount: 0m, IsWaiver: false);
        var rows = new List<(YearMonth, decimal, decimal, decimal, PlanPeriodState)>();
        foreach (var (month, accrued, pause) in months)
        {
            var settled = 0m;
            var fromWaivers = 0m;
            while (settled < accrued && (piece.Amount > 0m || credit.Count > 0))
            {
                if (piece.Amount == 0m)
                {
                    piece = credit.Dequeue();
                    continue;
                }

                var take = Math.Min(piece.Amount, accrued - settled);
                piece.Amount -= take;
                settled += take;
                fromWaivers += piece.IsWaiver ? take : 0m;
            }

            var state = pause == PauseMode.Shift ? PlanPeriodState.Paused
                : pause == PauseMode.Skip ? PlanPeriodState.Skipped
                : month > current ? PlanPeriodState.Future
                : settled == 0m ? PlanPeriodState.Unpaid
                : settled < accrued ? PlanPeriodState.PartlyPaid
                : fromWaivers > 0m ? PlanPeriodState.Waived
                : PlanPeriodState.Paid;
            rows.Add((month, accrued, settled, fromWaivers, state));
        }

        return (rows, effective);
    }

    // The listed months: with an end, the plan's months counted one by one (a skip-paused month uses one up, a shift-paused month
    // none), unless an open shift pause is reached, which leaves the end unknown; without a known end, every month through the current one.
    private static List<(YearMonth Month, decimal Accrued, PauseMode? Pause)> Months(Plan plan, YearMonth current)
    {
        if (plan.ValidTo is { } end)
        {
            var counted = new List<(YearMonth, decimal, PauseMode?)>();
            var left = YearMonth.MonthsBetween(plan.ValidFrom, end) + 1;
            var known = true;
            for (var month = plan.ValidFrom; left > 0; month = month.Next())
            {
                var pause = PauseIn(plan, month);
                if (pause is { Mode: PauseMode.Shift, To: null })
                {
                    known = false;
                    break;
                }

                if (pause?.Mode != PauseMode.Shift)
                {
                    left--;
                }

                counted.Add((month, pause is null ? AmountIn(plan, month) : 0m, pause?.Mode));
            }

            if (known)
            {
                return counted;
            }
        }

        var listed = new List<(YearMonth, decimal, PauseMode?)>();
        for (var month = plan.ValidFrom; month <= current; month = month.Next())
        {
            var pause = PauseIn(plan, month);
            listed.Add((month, pause is null ? AmountIn(plan, month) : 0m, pause?.Mode));
        }

        return listed;
    }

    private static PlanPause? PauseIn(Plan plan, YearMonth month) =>
        plan.Pauses.FirstOrDefault(pause => month >= pause.From && (pause.To is null || month <= pause.To));

    // The version with the latest start at or before the month, the later one written on a tie.
    private static decimal AmountIn(Plan plan, YearMonth month) =>
        plan.Versions.Select((version, index) => (version, index))
            .Where(candidate => candidate.version.From <= month)
            .OrderBy(candidate => candidate.version.From)
            .ThenBy(candidate => candidate.index)
            .Last().version.Amount.Amount;

    private static PlanVersion Version(YearMonth from, decimal amount) => new(JournalEntryId.From(Guid.CreateVersion7()), from, Pln(amount));

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);
}
