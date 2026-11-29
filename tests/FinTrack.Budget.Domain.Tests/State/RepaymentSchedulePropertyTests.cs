using CsCheck;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>
/// Property-based tests of repayment plans (plan 1b B8, B13) against an independent month walk: what a schedule expects by every month
/// and how far behind the loan is; the first changed month that invariant 6 reports for any added version; and a version from the
/// current month or later never changes an earlier month. Each sample builds its own journal, so the parallel runs share nothing.
/// </summary>
public class RepaymentSchedulePropertyTests
{
    private static readonly DateOnly[] Todays = [new(2026, 6, 1), new(2026, 6, 15), new(2026, 6, 30)];

    // A version: its first month (counted from the current month), its amount and how many days before today it was written.
    private static readonly Gen<(int From, int Amount, int DaysBack)> Versions = Gen.Select(Gen.Int[-12, 4], Gen.Int[1, 400], Gen.Int[0, 3]);

    [Fact]
    public void ExpectedAndBehind_MatchAnIndependentMonthWalk() =>
        Gen.Select(Gen.Int[0, 2], Gen.Int[1, 3000], Versions.Array[1, 6], Gen.Int[0, 100].Array[0, 4], Gen.Int[0, 5])
            .Sample((todayIndex, principal, versions, repayments, reversed) =>
            {
                var journal = new LoanJournal(Todays[todayIndex]);
                var borrow = journal.Borrow(principal, journal.Today.AddDays(-500));
                var entries = new List<JournalEntry> { borrow };
                var written = versions.Select(version => journal.Schedule(borrow, version.Amount, journal.CurrentMonth.AddMonths(version.From), journal.Today.AddDays(-version.DaysBack))).ToList();
                entries.AddRange(written);

                // Repayments of a share of the principal each, never above it in total.
                var repaid = 0m;
                foreach (var share in repayments)
                {
                    var amount = Math.Min(principal - repaid, Math.Round(principal * share / 100m, 2));
                    if (amount > 0m)
                    {
                        entries.Add(journal.Repay(borrow, amount, journal.Today.AddDays(-share)));
                        repaid += amount;
                    }
                }

                // Sometimes one version is reversed (never the only one).
                var effective = written.ToList();
                if (reversed < written.Count && written.Count > 1)
                {
                    entries.Add(journal.Reverse(written[reversed]));
                    effective.RemoveAt(reversed);
                }

                var state = journal.Replay([.. entries]);
                var loan = state.FindLoan(borrow.LoanId)!;
                var walk = Walk(effective, principal, journal.CurrentMonth.AddMonths(6));
                foreach (var (month, expected) in walk)
                {
                    if (RepaymentSchedule.ExpectedBy(loan, month).Amount != expected)
                    {
                        return false;
                    }
                }

                var start = effective.Min(version => version.From);
                var byNow = walk.GetValueOrDefault(journal.CurrentMonth);
                var standing = state.RepaymentStandingOf(loan)!;
                return standing.From == start
                    && standing.ExpectedByNow.Amount == byNow
                    && standing.Behind.Amount == Math.Max(0m, byNow - repaid)
                    && standing.Amount.Amount == AmountIn(effective, journal.CurrentMonth < start ? start : journal.CurrentMonth)
                    && byNow <= principal;
            });

    [Fact]
    public void TheFirstChangedPastMonth_IsTheFirstMonthWhoseExpectedFigureChanged() =>
        Gen.Select(Gen.Int[0, 2], Gen.Int[1, 3000], Versions.Array[0, 5], Versions, Gen.Bool)
            .Sample((todayIndex, principal, versions, added, reverse) =>
            {
                var journal = new LoanJournal(Todays[todayIndex]);
                var borrow = journal.Borrow(principal, journal.Today.AddDays(-500));
                var existing = versions.Select(version => journal.Schedule(borrow, version.Amount, journal.CurrentMonth.AddMonths(version.From), journal.Today.AddDays(-version.DaysBack))).ToList();

                // Either a new version, or the reversal of an existing one.
                JournalEntry change;
                List<RepaymentPlanChanged> afterVersions;
                if (reverse && existing.Count > 0)
                {
                    var target = existing[added.Amount % existing.Count];
                    change = journal.Reverse(target);
                    afterVersions = [.. existing.Where(version => version != target)];
                }
                else
                {
                    var version = journal.Schedule(borrow, added.Amount, journal.CurrentMonth.AddMonths(added.From), journal.Today.AddDays(-added.DaysBack));
                    change = version;
                    afterVersions = [.. existing, version];
                }

                var before = journal.Replay([borrow, .. existing]);
                var after = journal.Replay([borrow, .. existing, change]);

                YearMonth? expected = null;
                if (existing.Count > 0)
                {
                    var first = Walk(existing, principal, journal.CurrentMonth.Previous());
                    var second = afterVersions.Count == 0 ? new Dictionary<YearMonth, decimal>() : Walk(afterVersions, principal, journal.CurrentMonth.Previous());
                    expected = first.Keys.Union(second.Keys).Order()
                        .Where(month => first.GetValueOrDefault(month) != second.GetValueOrDefault(month))
                        .Select(month => (YearMonth?)month)
                        .FirstOrDefault();
                }

                return before.FirstPastPeriodChange(after) == expected;
            });

    [Fact]
    public void AVersionFromTheCurrentMonthOrLater_NeverChangesAnEarlierMonth() =>
        Gen.Select(Gen.Int[0, 2], Gen.Int[1, 3000], Versions.Array[0, 5], Gen.Int[0, 6], Gen.Int[1, 400])
            .Sample((todayIndex, principal, versions, ahead, amount) =>
            {
                var journal = new LoanJournal(Todays[todayIndex]);
                var borrow = journal.Borrow(principal, journal.Today.AddDays(-500));
                JournalEntry[] existing =
                [
                    borrow,
                    .. versions.Select(version => journal.Schedule(borrow, version.Amount, journal.CurrentMonth.AddMonths(version.From), journal.Today.AddDays(-version.DaysBack))),
                ];

                var after = journal.Replay([.. existing, journal.Schedule(borrow, amount, journal.CurrentMonth.AddMonths(ahead))]);

                return journal.Replay(existing).FirstPastPeriodChange(after) is null;
            });

    // Expected by each month from the schedule's start through "last", walked month by month: the amount of the version with the
    // latest "from" at or before the month (of one month, the one written later: later date, then later in the list), summed and
    // capped at the principal.
    private static Dictionary<YearMonth, decimal> Walk(IReadOnlyList<RepaymentPlanChanged> versions, decimal principal, YearMonth last)
    {
        var expected = new Dictionary<YearMonth, decimal>();
        var sum = 0m;
        for (var month = versions.Min(version => version.From); month <= last; month = month.Next())
        {
            sum += AmountIn(versions, month);
            expected[month] = Math.Min(principal, sum);
        }

        return expected;
    }

    private static decimal AmountIn(IReadOnlyList<RepaymentPlanChanged> versions, YearMonth month) =>
        versions
            .Select((version, index) => (version, index))
            .Where(pair => pair.version.From <= month)
            .OrderBy(pair => pair.version.From)
            .ThenBy(pair => pair.version.OccurredOn)
            .ThenBy(pair => pair.index)
            .Select(pair => pair.version.Amount.Amount)
            .LastOrDefault();
}
