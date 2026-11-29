using CsCheck;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Time;
using static FinTrack.Budget.Domain.Tests.State.LoanJournal;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>
/// What a loan's repayment plan is overdue (attention kind <c>RepaymentBehind</c>, plan 1b B19, step 13): what was expected by the
/// end of the month before the current one and not repaid, and the oldest month not covered; the current month is due during the
/// month. Examples, then a property against an independent month walk. Today is 15 June 2026. Invented numbers only.
/// </summary>
public class RepaymentOverdueTests
{
    private static readonly DateOnly[] Todays = [new(2026, 6, 1), new(2026, 6, 15), new(2026, 6, 30)];

    private readonly LoanJournal journal = new(new DateOnly(2026, 6, 15));

    [Fact]
    public void ALoanWithoutASchedule_IsNeverOverdue()
    {
        var borrow = journal.Borrow(1000m, new DateOnly(2025, 1, 10));

        Overdue(journal.Replay(borrow), borrow).ShouldBeNull();
    }

    [Fact]
    public void ALoanBehindOnlyInTheCurrentMonth_IsNotOverdue()
    {
        var borrow = journal.Borrow(1000m, new DateOnly(2026, 5, 10));

        var state = journal.Replay(borrow, journal.Schedule(borrow, 100m, Month(2026, 6), new DateOnly(2026, 5, 10)));

        state.RepaymentStandingOf(state.FindLoan(borrow.LoanId)!)!.Behind.ShouldBe(Pln(100m));
        Overdue(state, borrow).ShouldBeNull();
    }

    [Fact]
    public void AnOverdueLoan_OwesWhatWasExpectedByLastMonth_SinceTheOldestMonthNotCovered()
    {
        var borrow = journal.Borrow(1000m, new DateOnly(2026, 3, 10));

        // Expected by April 100, by May 200; 150 repaid, so May is the oldest month not covered.
        var state = journal.Replay(
            borrow,
            journal.Schedule(borrow, 100m, Month(2026, 4), new DateOnly(2026, 3, 10)),
            journal.Repay(borrow, 150m, new DateOnly(2026, 5, 5)));

        Overdue(state, borrow).ShouldBe(new RepaymentOverdue(Pln(50m), Month(2026, 5)));
    }

    [Fact]
    public void AVersionChange_CountsFromItsMonth_InTheOverdueAmountAndItsSince()
    {
        var borrow = journal.Borrow(2000m, new DateOnly(2026, 1, 10));

        // Expected by February 100, March 200, April 500, May 800; 250 repaid.
        var state = journal.Replay(
            borrow,
            journal.Schedule(borrow, 100m, Month(2026, 2), new DateOnly(2026, 1, 10)),
            journal.Schedule(borrow, 300m, Month(2026, 4), new DateOnly(2026, 3, 20)),
            journal.Repay(borrow, 250m, new DateOnly(2026, 3, 25)));

        Overdue(state, borrow).ShouldBe(new RepaymentOverdue(Pln(550m), Month(2026, 4)));
    }

    [Fact]
    public void WhatIsExpected_NeverExceedsThePrincipal()
    {
        var borrow = journal.Borrow(300m, new DateOnly(2025, 12, 10));

        var state = journal.Replay(borrow, journal.Schedule(borrow, 100m, Month(2026, 1), new DateOnly(2025, 12, 10)));

        Overdue(state, borrow).ShouldBe(new RepaymentOverdue(Pln(300m), Month(2026, 1)));
    }

    [Fact]
    public void AClosedLoan_IsNotOverdue_AndReversingItsLastRepayment_MakesItOverdueAgain()
    {
        var borrow = journal.Borrow(300m, new DateOnly(2025, 12, 10));
        var schedule = journal.Schedule(borrow, 100m, Month(2026, 1), new DateOnly(2025, 12, 10));
        var first = journal.Repay(borrow, 100m, new DateOnly(2026, 1, 20));
        var last = journal.Repay(borrow, 200m, new DateOnly(2026, 2, 20));

        Overdue(journal.Replay(borrow, schedule, first, last), borrow).ShouldBeNull();
        Overdue(journal.Replay(borrow, schedule, first, last, journal.Reverse(last)), borrow).ShouldBe(new RepaymentOverdue(Pln(200m), Month(2026, 2)));
    }

    [Fact]
    public void InTheFirstMonthOfTheCalendar_NothingIsOverdue()
    {
        var loan = new Loan(LoanId.From(Guid.CreateVersion7()), BucketId.From(Guid.CreateVersion7()), null, Pln(100m), new DateOnly(1, 1, 1), Pln(0m), null)
        {
            RepaymentPlan = [new RepaymentVersion(YearMonth.MinValue, Pln(10m))],
        };

        RepaymentSchedule.Overdue(loan, YearMonth.MinValue).ShouldBeNull();
        RepaymentSchedule.Overdue(loan, YearMonth.MinValue.Next()).ShouldBe(new RepaymentOverdue(Pln(10m), YearMonth.MinValue));
    }

    [Fact]
    public void Overdue_MatchesAnIndependentMonthWalk() =>
        Gen.Select(Gen.Int[0, 2], Gen.Int[1, 3000], Gen.Select(Gen.Int[-12, 4], Gen.Int[1, 400], Gen.Int[0, 3]).Array[1, 6], Gen.Int[0, 100].Array[0, 4])
            .Sample((todayIndex, principal, versions, repayments) =>
            {
                var loans = new LoanJournal(Todays[todayIndex]);
                var borrow = loans.Borrow(principal, loans.Today.AddDays(-500));
                var written = versions.Select(version => loans.Schedule(borrow, version.Item2, loans.CurrentMonth.AddMonths(version.Item1), loans.Today.AddDays(-version.Item3))).ToList();
                var entries = new List<JournalEntry> { borrow };
                entries.AddRange(written);

                var repaid = 0m;
                foreach (var share in repayments)
                {
                    var amount = Math.Min(principal - repaid, Math.Round(principal * share / 100m, 2));
                    if (amount > 0m)
                    {
                        entries.Add(loans.Repay(borrow, amount, loans.Today.AddDays(-share)));
                        repaid += amount;
                    }
                }

                var actual = RepaymentSchedule.Overdue(loans.Replay([.. entries]).FindLoan(borrow.LoanId)!, loans.CurrentMonth);

                // The walk: expected by each month from the earliest version, capped at the principal.
                var expectedBy = new SortedDictionary<YearMonth, decimal>();
                var running = 0m;
                for (var month = written.Min(version => version.From); month < loans.CurrentMonth; month = month.Next())
                {
                    var inForce = written.Where(version => version.From <= month)
                        .OrderBy(version => version.From).ThenBy(version => version.OccurredOn).ThenBy(version => version.RecordedAt).LastOrDefault();
                    running = Math.Min(principal, running + (inForce?.Amount.Amount ?? 0m));
                    expectedBy[month] = running;
                }

                var lastMonth = loans.CurrentMonth.AddMonths(-1);
                var overdue = Math.Max(0m, expectedBy.GetValueOrDefault(lastMonth) - repaid);
                if (overdue == 0m)
                {
                    return actual is null;
                }

                var since = expectedBy.First(pair => pair.Value > repaid).Key;
                return actual is not null && actual.Amount.Amount == overdue && actual.Since == since && actual.Since <= lastMonth;
            });

    private static RepaymentOverdue? Overdue(BudgetState state, Borrow borrow) =>
        RepaymentSchedule.Overdue(state.FindLoan(borrow.LoanId)!, state.CurrentMonth);
}
