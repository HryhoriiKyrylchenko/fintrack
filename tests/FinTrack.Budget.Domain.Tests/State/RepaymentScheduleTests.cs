using FinTrack.Budget.Domain.Loans;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;
using static FinTrack.Budget.Domain.Tests.State.LoanJournal;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>
/// A loan's repayment plan (ARCHITECTURE 4.4, plan 1b B13) as the state builder derives it and <see cref="RepaymentSchedule"/> reads
/// it: the versions gathered by loan ID, the amount of a month (the later version on a tie), the start, expected by a month (the
/// current month included, never above the principal) and behind. Today is 15 March 2026.
/// </summary>
public class RepaymentScheduleTests
{
    private static readonly DateOnly Today = new(2026, 3, 15);

    private readonly LoanJournal journal = new(Today);

    [Fact]
    public void ALoanWithoutAPlan_HasNoSchedule()
    {
        var borrow = journal.Borrow(1000m, Today.AddDays(-60));

        var state = journal.Replay(borrow);

        var loan = state.FindLoan(borrow.LoanId)!;
        loan.RepaymentPlan.ShouldBeEmpty();
        RepaymentSchedule.Start(loan).ShouldBeNull();
        RepaymentSchedule.ExpectedBy(loan, Month(2026, 3)).ShouldBe(Money.Zero(Currency.Pln));
        state.RepaymentStandingOf(loan).ShouldBeNull();
    }

    [Fact]
    public void ExpectedByNow_IncludesTheCurrentMonth()
    {
        // 250 a month from last month: by the end of this month 500 is expected; 200 repaid leaves 300 behind.
        var borrow = journal.Borrow(1000m, Today.AddDays(-80));
        var state = journal.Replay(borrow, journal.Schedule(borrow, 250m, Month(2026, 2)), journal.Repay(borrow, 200m, Today.AddDays(-20)));

        var standing = state.RepaymentStandingOf(state.FindLoan(borrow.LoanId)!).ShouldNotBeNull();

        standing.ShouldBe(new RepaymentStanding(Pln(250m), Month(2026, 2), Pln(500m), Pln(300m)));
    }

    [Fact]
    public void EachMonth_TakesTheVersionInForce()
    {
        var borrow = journal.Borrow(5000m, Today.AddDays(-100));
        var state = journal.Replay(borrow, journal.Schedule(borrow, 100m, Month(2026, 1)), journal.Schedule(borrow, 300m, Month(2026, 3)));
        var loan = state.FindLoan(borrow.LoanId)!;

        RepaymentSchedule.AmountIn(loan, Month(2025, 12)).ShouldBe(Money.Zero(Currency.Pln));
        RepaymentSchedule.AmountIn(loan, Month(2026, 2)).ShouldBe(Pln(100m));
        RepaymentSchedule.AmountIn(loan, Month(2026, 3)).ShouldBe(Pln(300m));
        RepaymentSchedule.AmountIn(loan, Month(2027, 3)).ShouldBe(Pln(300m));
        RepaymentSchedule.ExpectedBy(loan, Month(2025, 12)).ShouldBe(Money.Zero(Currency.Pln));
        RepaymentSchedule.ExpectedBy(loan, Month(2026, 1)).ShouldBe(Pln(100m));
        RepaymentSchedule.ExpectedBy(loan, Month(2026, 3)).ShouldBe(Pln(500m));
        state.RepaymentStandingOf(loan)!.Amount.ShouldBe(Pln(300m));
        state.RepaymentStandingOf(loan)!.Behind.ShouldBe(Pln(500m));
    }

    [Fact]
    public void OfTwoVersionsFromOneMonth_TheLaterInReplayOrderWins()
    {
        var borrow = journal.Borrow(5000m, Today.AddDays(-100));
        var first = journal.Schedule(borrow, 100m, Month(2026, 2));
        var second = journal.Schedule(borrow, 200m, Month(2026, 2));

        var loan = journal.Replay(borrow, second, first).FindLoan(borrow.LoanId)!;
        RepaymentSchedule.AmountIn(loan, Month(2026, 2)).ShouldBe(Pln(200m));

        // Dated a day earlier, the second version replays first, so the first one wins.
        var earlier = journal.Schedule(borrow, 300m, Month(2026, 2), Today.AddDays(-1));
        RepaymentSchedule.AmountIn(journal.Replay(borrow, first, earlier).FindLoan(borrow.LoanId)!, Month(2026, 2)).ShouldBe(Pln(100m));
    }

    [Fact]
    public void TheScheduleStartsAtItsEarliestVersion_WhicheverCameFirst()
    {
        var borrow = journal.Borrow(5000m, Today.AddDays(-100));
        var state = journal.Replay(borrow, journal.Schedule(borrow, 100m, Month(2026, 2)), journal.Schedule(borrow, 50m, Month(2026, 1)));
        var loan = state.FindLoan(borrow.LoanId)!;

        RepaymentSchedule.Start(loan).ShouldBe(Month(2026, 1));
        RepaymentSchedule.ExpectedBy(loan, Month(2026, 3)).ShouldBe(Pln(250m));
        state.RepaymentStandingOf(loan)!.From.ShouldBe(Month(2026, 1));
    }

    [Fact]
    public void AScheduleThatStartsLater_ExpectsNothingYet_AndShowsItsFirstAmount()
    {
        var borrow = journal.Borrow(1000m, Today.AddDays(-10));
        var state = journal.Replay(borrow, journal.Schedule(borrow, 400m, Month(2026, 7)), journal.Schedule(borrow, 250m, Month(2026, 5)));

        state.RepaymentStandingOf(state.FindLoan(borrow.LoanId)!)
            .ShouldBe(new RepaymentStanding(Pln(250m), Month(2026, 5), Money.Zero(Currency.Pln), Money.Zero(Currency.Pln)));
    }

    [Fact]
    public void Expected_NeverExceedsThePrincipal()
    {
        var borrow = journal.Borrow(300m, Today.AddDays(-100));
        var loan = journal.Replay(borrow, journal.Schedule(borrow, 200m, Month(2026, 1))).FindLoan(borrow.LoanId)!;

        RepaymentSchedule.ExpectedBy(loan, Month(2026, 1)).ShouldBe(Pln(200m));
        RepaymentSchedule.ExpectedBy(loan, Month(2026, 2)).ShouldBe(Pln(300m));
        RepaymentSchedule.ExpectedBy(loan, Month(2026, 3)).ShouldBe(Pln(300m));
        RepaymentSchedule.ExpectedBy(loan, Month(2030, 12)).ShouldBe(Pln(300m));
    }

    [Fact]
    public void RepaidAhead_IsNotBehind()
    {
        var borrow = journal.Borrow(1000m, Today.AddDays(-100));
        var state = journal.Replay(borrow, journal.Schedule(borrow, 100m, Month(2026, 2)), journal.Repay(borrow, 250m, Today.AddDays(-50)));

        state.RepaymentStandingOf(state.FindLoan(borrow.LoanId)!)!.Behind.ShouldBe(Money.Zero(Currency.Pln));
    }

    [Fact]
    public void AClosedLoan_IsNotBehind_AndReversingARepaymentBringsItBack()
    {
        var borrow = journal.Borrow(300m, Today.AddDays(-100));
        var schedule = journal.Schedule(borrow, 100m, Month(2026, 1));
        var repaid = journal.Repay(borrow, 300m, Today.AddDays(-5));

        var closed = journal.Replay(borrow, schedule, repaid);
        var loan = closed.FindLoan(borrow.LoanId)!;
        loan.Status.ShouldBe(LoanStatus.Closed);
        closed.RepaymentStandingOf(loan).ShouldBe(new RepaymentStanding(Pln(100m), Month(2026, 1), Pln(300m), Money.Zero(Currency.Pln)));

        var reopened = journal.Replay(borrow, schedule, repaid, journal.Reverse(repaid));
        reopened.RepaymentStandingOf(reopened.FindLoan(borrow.LoanId)!)!.Behind.ShouldBe(Pln(300m));
    }

    [Fact]
    public void AVersionReplayedBeforeItsBorrow_StillBelongsToIt_AndLoansDoNotShareVersions()
    {
        var borrow = journal.Borrow(1000m, Today.AddDays(-5));
        var other = journal.Borrow(1000m, Today.AddDays(-5));
        var state = journal.Replay(borrow, other, journal.Schedule(borrow, 100m, Month(2026, 3), Today.AddDays(-30)));

        state.FindLoan(borrow.LoanId)!.RepaymentPlan.ShouldBe([new RepaymentVersion(Month(2026, 3), Pln(100m))]);
        state.FindLoan(other.LoanId)!.RepaymentPlan.ShouldBeEmpty();
        state.Loans.Single(loan => loan.LoanId == borrow.LoanId).RepaymentPlan.Count.ShouldBe(1);
    }

    [Fact]
    public void AReversedVersion_DoesNotCount_AndAVersionOfNoLoanIsIgnored()
    {
        var borrow = journal.Borrow(1000m, Today.AddDays(-50));
        var reversedBorrow = journal.Borrow(1000m, Today.AddDays(-50));
        var schedule = journal.Schedule(borrow, 100m, Month(2026, 2));

        var state = journal.Replay(borrow, schedule, journal.Reverse(schedule), reversedBorrow, journal.Schedule(reversedBorrow, 1m, Month(2026, 3)), journal.Reverse(reversedBorrow));

        state.FindLoan(borrow.LoanId)!.RepaymentPlan.ShouldBeEmpty();
        state.FindLoan(reversedBorrow.LoanId).ShouldBeNull();
        state.Loans.Count.ShouldBe(1);
    }

    [Fact]
    public void AVersion_ChangesNoBalance()
    {
        var borrow = journal.Borrow(1000m, Today.AddDays(-50));
        var without = journal.Replay(borrow);

        var with = journal.Replay(borrow, journal.Schedule(borrow, 100m, Month(2026, 2)));

        with.Balances.ShouldBe(without.Balances);
        with.FindLoan(borrow.LoanId)!.Outstanding.ShouldBe(Pln(1000m));
    }

    [Fact]
    public void TheExpectedFigure_AtTheLastMonthOfTheRange_Stops()
    {
        var borrow = journal.Borrow(1000m, Today.AddDays(-50));
        var state = journal.Replay(borrow, journal.Schedule(borrow, 100m, Month(9999, 11)));

        RepaymentSchedule.ExpectedBy(state.FindLoan(borrow.LoanId)!, YearMonth.MaxValue).ShouldBe(Pln(200m));
    }
}
