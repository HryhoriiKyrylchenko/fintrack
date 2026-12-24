using CsCheck;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Time;
using static FinTrack.Budget.Domain.Tests.State.MonthEndHistories;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>
/// Month-end checkpoints and what a plan did in each month (plan 2 C6, step 6) for random journals over several months: every
/// checkpoint equals one <see cref="BudgetState.Replay"/> of the entries dated through its day plus every reversal; a plan's monthly
/// contributions and waivers add up to its totals, the contributions also against sums filtered from the journal; the current month's
/// carried shortfall is <see cref="PlanSchedule.Standing"/>'s due amount, and every month's accrual and carried shortfall equal an
/// independent month walk.
/// </summary>
public class MonthEndPropertyTests
{
    private static BudgetState Final(List<JournalEntry> entries) => BudgetState.Replay(OwnerBuckets, entries, Today);

    private static IEnumerable<YearMonth> Months()
    {
        for (var month = FirstMonth; month <= CurrentMonth; month = month.Next())
        {
            yield return month;
        }
    }

    [Fact]
    public void TheHistories_ReachEveryKindOfEntry_AndEveryPlanFeature()
    {
        var kinds = new HashSet<string>();

        Histories.Sample(
            operations =>
            {
                var entries = Build(operations);
                var state = Final(entries);
                var seen = new List<string>(entries.Select(KindOf));
                if (state.Plans.Any(plan => plan.Contributions.Count > 0))
                {
                    seen.Add("contributed plan");
                }

                if (state.Plans.Any(plan => plan.Cap is not null && Months().Any(month => PlanSchedule.StandingAt(plan, month).Accrued < plan.AmountIn(month) && PlanSchedule.StandingAt(plan, month).Accrued.Amount > 0m)))
                {
                    seen.Add("capped plan");
                }

                if (state.Plans.Any(plan => plan.Waivers.Count > 0 && Months().Any(month => PlanSchedule.StandingAt(plan, month).Waived.Amount > 0m)))
                {
                    seen.Add("effective waiver");
                }

                if (state.Plans.Any(plan => plan.Pauses.Any(pause => pause.Mode == PauseMode.Shift)))
                {
                    seen.Add("shift pause");
                }

                if (state.Plans.Any(plan => plan.Pauses.Any(pause => pause.Mode == PauseMode.Skip)))
                {
                    seen.Add("skip pause");
                }

                if (state.Plans.Any(plan => Months().Any(month => PlanSchedule.StandingAt(plan, month).ShortfallCarriedOut.Amount > 0m)))
                {
                    seen.Add("carried shortfall");
                }

                if (entries.OfType<Reversal>().Any(reversal => entries.Any(entry => entry.EntryId == reversal.ReversedEntryId && entry.OccurredOn < reversal.OccurredOn)))
                {
                    seen.Add("reversal after the entry");
                }

                if (state.Loans.Any(loan => loan.RepaymentPlan.Count > 0))
                {
                    seen.Add("repayment plan");
                }

                if (state.LimitBreaches.Count > 0)
                {
                    seen.Add("limit breach");
                }

                lock (kinds)
                {
                    kinds.UnionWith(seen);
                }
            },
            iter: 300);

        new[]
        {
            "Deposit", "Spend", "OpeningBalance", "Adjustment", "Transfer", "Borrow", "Repayment", "RepaymentPlanChanged", "PlanCreated", "PlanAmountChanged",
            "PlanEndChanged", "PlanPaused", "PlanPauseChanged", "ShortfallWaived", "LimitChanged", "Reversal",
            "contributed plan", "capped plan", "effective waiver", "shift pause", "skip pause", "carried shortfall", "reversal after the entry", "repayment plan", "limit breach",
        }.ShouldBeSubsetOf(kinds);
    }

    [Fact]
    public void EveryCheckpoint_EqualsAReplayOfTheEntriesDatedThroughItsDay_PlusEveryReversal() =>
        Histories.Sample(operations =>
        {
            var entries = Build(operations);
            var ends = BudgetState.ReplayMonthEnds(OwnerBuckets, Enumerable.Reverse(entries), Today, FirstMonth, CurrentMonth);

            ends.Select(end => end.Month).ShouldBe(Months());
            foreach (var end in ends)
            {
                var expected = BudgetState.Replay(OwnerBuckets, entries.Where(entry => entry is Reversal || entry.OccurredOn <= end.Day), end.Day);
                StateView.Describe(end.State, OwnerBuckets).ShouldBe(StateView.Describe(expected, OwnerBuckets), $"on {end.Day:O}");
            }
        });

    [Fact]
    public void ACheckpointsRange_DoesNotChangeItsStates() =>
        Gen.Select(Histories, Gen.Int[0, 4], Gen.Int[0, 3]).Sample((operations, skipFirst, skipLast) =>
        {
            var entries = Build(operations);
            var all = BudgetState.ReplayMonthEnds(OwnerBuckets, entries, Today, FirstMonth, CurrentMonth);
            var narrow = BudgetState.ReplayMonthEnds(OwnerBuckets, entries, Today, FirstMonth.AddMonths(skipFirst), CurrentMonth.AddMonths(-skipLast));

            foreach (var end in narrow)
            {
                var wide = all.Single(other => other.Month == end.Month);
                StateView.Describe(end.State, OwnerBuckets).ShouldBe(StateView.Describe(wide.State, OwnerBuckets));
            }
        });

    [Fact]
    public void PerPlan_TheMonthlyContributionsAndWaivers_AddUpToTheTotals_AndMatchTheJournal() =>
        Histories.Sample(operations =>
        {
            var entries = Build(operations);
            var state = Final(entries);
            var reversed = entries.OfType<Reversal>().Select(reversal => reversal.ReversedEntryId.Value).ToHashSet();
            var effective = entries.Where(entry => entry is not Reversal && !reversed.Contains(entry.Id)).ToList();

            foreach (var plan in state.Plans)
            {
                var rows = Months().Select(month => PlanSchedule.StandingAt(plan, month)).ToList();

                rows.Sum(row => row.Contributed.Amount).ShouldBe(plan.Contributed.Amount);
                rows.Sum(row => row.Waived.Amount).ShouldBe(state.StandingOf(plan).Waived.Amount);
                foreach (var row in rows)
                {
                    var fromJournal = effective.OfType<Deposit>().Where(deposit => deposit.PlanId == plan.PlanId && YearMonth.FromDate(deposit.OccurredOn) == row.Month).Sum(deposit => deposit.Amount.Amount)
                        + effective.OfType<Transfer>().Where(transfer => transfer.PlanId == plan.PlanId && YearMonth.FromDate(transfer.OccurredOn) == row.Month).Sum(transfer => transfer.ToAmount.Amount);
                    row.Contributed.Amount.ShouldBe(fromJournal, $"plan {plan.PlanId} in {row.Month}");
                }
            }
        });

    [Fact]
    public void TheCurrentMonth_CarriesOutTheDueAmountOfStanding_AndTheAccrualsAddUpToItsAccrued() =>
        Histories.Sample(operations =>
        {
            var state = Final(Build(operations));

            foreach (var plan in state.Plans)
            {
                var standing = state.StandingOf(plan);
                PlanSchedule.StandingAt(plan, state.CurrentMonth).ShortfallCarriedOut.ShouldBe(standing.DueNow);
                Months().Sum(month => PlanSchedule.StandingAt(plan, month).Accrued.Amount).ShouldBe(standing.Accrued.Amount);
            }
        });

    [Fact]
    public void TheActivityOverARange_IsStandingAtsAccrualAndContribution_ForEveryMonth() =>
        Histories.Sample(operations =>
        {
            // From before the first month through after the current one.
            List<YearMonth> months = [FirstMonth.AddMonths(-1), .. Months(), CurrentMonth.Next(), CurrentMonth.AddMonths(2)];
            foreach (var plan in Final(Build(operations)).Plans)
            {
                PlanSchedule.ActivityIn(plan, months).ShouldBe(months.Select(month =>
                {
                    var standing = PlanSchedule.StandingAt(plan, month);
                    return new PlanMonthActivity(month, standing.Accrued, standing.Contributed);
                }));
            }
        });

    [Fact]
    public void EachMonthsAccrual_IsTheIndependentMonthWalk_CappedPlansIncluded() =>
        Histories.Sample(operations =>
        {
            var entries = Build(operations);
            var state = Final(entries);
            var walk = new Walk(Effective(entries), state.Plans);

            foreach (var plan in state.Plans)
            {
                foreach (var month in Months())
                {
                    var accrued = PlanSchedule.StandingAt(plan, month).Accrued.Amount;

                    accrued.ShouldBe(PlanSchedule.Accrual(plan, month).Amount);
                    accrued.ShouldBe(walk.Accrual(plan, month), $"plan {plan.PlanId} in {month}");
                }
            }
        });

    [Fact]
    public void TheShortfallCarriedOut_IsWhatAccruedExceedsWhatWasContributedAndWaived_Through_EachMonth() =>
        Histories.Sample(operations =>
        {
            var entries = Build(operations);
            var effective = Effective(entries);
            var state = Final(entries);
            var walk = new Walk(effective, state.Plans);

            foreach (var plan in state.Plans)
            {
                var waivers = walk.EffectiveWaivers(plan);
                foreach (var month in Months())
                {
                    var accrued = Months().Where(other => other <= month).Sum(other => walk.Accrual(plan, other));
                    var contributed = effective.OfType<Deposit>().Where(deposit => deposit.PlanId == plan.PlanId && YearMonth.FromDate(deposit.OccurredOn) <= month).Sum(deposit => deposit.Amount.Amount)
                        + effective.OfType<Transfer>().Where(transfer => transfer.PlanId == plan.PlanId && YearMonth.FromDate(transfer.OccurredOn) <= month).Sum(transfer => transfer.ToAmount.Amount);
                    var waived = waivers.Where(waiver => waiver.Month <= month).Sum(waiver => waiver.Effective);

                    PlanSchedule.StandingAt(plan, month).ShortfallCarriedOut.Amount.ShouldBe(Math.Max(0m, accrued - contributed - waived), $"plan {plan.PlanId} in {month}");
                    PlanSchedule.StandingAt(plan, month).Waived.Amount.ShouldBe(waivers.Where(waiver => waiver.Month == month).Sum(waiver => waiver.Effective));
                }
            }
        });

    // The effective entries (not a reversal, not reversed) in replay order (date, then recorded instant; the generator's instants differ).
    private static List<JournalEntry> Effective(List<JournalEntry> entries)
    {
        var reversed = entries.OfType<Reversal>().Select(reversal => reversal.ReversedEntryId.Value).ToHashSet();
        return [.. entries.Where(entry => entry is not Reversal && !reversed.Contains(entry.Id)).OrderBy(entry => entry.OccurredOn).ThenBy(entry => entry.RecordedAt)];
    }

    // An independent walk over a plan's months, written without PlanSchedule or PlanCap. Uncapped: a skip-paused month uses up one of the
    // plan's months and accrues nothing, a shift-paused month uses up none, an open shift pause never ends. Capped (B12): a bucket's
    // plans, in the order they were created, share the room of the month: the limit in force on its first day less the bucket's
    // NetContributed from the effective journal entries dated before that day, never below zero (the room of LimitPropertyTests).
    private sealed class Walk(List<JournalEntry> effective, IReadOnlyList<Plan> plans)
    {
        public decimal Accrual(Plan plan, YearMonth month)
        {
            var uncapped = Uncapped(plan, month);
            if (uncapped <= 0m || Room(plan.BucketId, month) is not { } room)
            {
                return uncapped;
            }

            var earlier = plans.TakeWhile(other => other.PlanId != plan.PlanId).Where(other => other.BucketId == plan.BucketId).Sum(other => Uncapped(other, month));
            return Math.Min(uncapped, Math.Max(0m, room - earlier));
        }

        // Each waiver of the journal, in replay order, with the part that is effective: at most what the months before its own month still
        // lack after the contributions and the waivers before it in that order.
        public List<(YearMonth Month, decimal Effective)> EffectiveWaivers(Plan plan)
        {
            var result = new List<(YearMonth, decimal)>();
            var contributed = 0m;
            var settled = 0m;
            foreach (var entry in effective)
            {
                switch (entry)
                {
                    case Deposit deposit when deposit.PlanId == plan.PlanId:
                        contributed += deposit.Amount.Amount;
                        break;
                    case Transfer transfer when transfer.PlanId == plan.PlanId:
                        contributed += transfer.ToAmount.Amount;
                        break;
                    case ShortfallWaived waiver when waiver.PlanId == plan.PlanId:
                        var month = YearMonth.FromDate(waiver.OccurredOn);
                        var before = Enumerable.Range(0, Math.Max(0, YearMonth.MonthsBetween(plan.ValidFrom, month)))
                            .Sum(offset => Accrual(plan, plan.ValidFrom.AddMonths(offset)));
                        var amount = Math.Min(waiver.Amount.Amount, Math.Max(0m, before - contributed - settled));
                        settled += amount;
                        result.Add((month, amount));
                        break;
                }
            }

            return result;
        }

        private static decimal Uncapped(Plan plan, YearMonth month)
        {
            if (month < plan.ValidFrom)
            {
                return 0m;
            }

            var left = plan.ValidTo is { } end ? YearMonth.MonthsBetween(plan.ValidFrom, end) + 1 : int.MaxValue;
            var cursor = plan.ValidFrom;
            while (left > 0)
            {
                var pause = plan.Pauses.FirstOrDefault(candidate => cursor >= candidate.From && (candidate.To is null || cursor <= candidate.To));
                if (pause is not { Mode: PauseMode.Shift })
                {
                    left--;
                }

                if (cursor == month)
                {
                    return pause is null ? AmountIn(plan, month) : 0m;
                }

                cursor = cursor.Next();
            }

            return 0m;
        }

        private static decimal AmountIn(Plan plan, YearMonth month)
        {
            var amount = 0m;
            YearMonth? inForce = null;
            foreach (var version in plan.Versions)
            {
                if (version.From <= month && (inForce is null || version.From >= inForce))
                {
                    inForce = version.From;
                    amount = version.Amount.Amount;
                }
            }

            return amount;
        }

        // The room of a month: the limit on its first day minus the bucket's NetContributed after every entry dated before that day; null without a limit.
        private decimal? Room(BucketId bucket, YearMonth month)
        {
            var limit = effective.OfType<LimitChanged>().LastOrDefault(changed => changed.BucketId == bucket && changed.OccurredOn <= month.FirstDay);
            if (limit?.Limit is not { } limitAmount)
            {
                return null;
            }

            var net = 0m;
            foreach (var entry in effective.Where(entry => entry.OccurredOn < month.FirstDay))
            {
                net += entry switch
                {
                    Deposit deposit when deposit.BucketId == bucket => deposit.Amount.Amount,
                    OpeningBalance opening when opening.BucketId == bucket => opening.Amount.Amount,
                    Spend spend when spend.BucketId == bucket => -spend.Amount.Amount,
                    Adjustment adjustment when adjustment.BucketId == bucket => adjustment.Direction == AdjustmentDirection.Increase ? adjustment.Amount.Amount : -adjustment.Amount.Amount,
                    Transfer transfer => (transfer.ToBucketId == bucket ? transfer.ToAmount.Amount : 0m) - (transfer.FromBucketId == bucket ? transfer.FromAmount.Amount : 0m),
                    Borrow { ToBucketId: { } into } borrow when into == bucket => borrow.Principal.Amount,
                    Repayment { FromBucketId: { } source } repayment when source == bucket => -repayment.Amount.Amount,
                    _ => 0m,
                };
            }

            return Math.Max(0m, limitAmount.Amount - net);
        }
    }
}
