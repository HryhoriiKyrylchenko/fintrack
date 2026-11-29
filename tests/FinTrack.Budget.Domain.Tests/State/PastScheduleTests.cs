using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Time;
using static FinTrack.Budget.Domain.Tests.State.LoanJournal;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>
/// Invariant 6 for repayment plans (plan 1b B8, B13): <see cref="BudgetState.FirstPastPeriodChange"/> compares what each loan's
/// schedule expected by every month before the current one. A loan without a schedule has no past periods, so its first version may
/// start in the past; a later change or a reversal that alters an expected figure is reported with the first such month. Today is
/// 15 March 2026: February and earlier are past.
/// </summary>
public class PastScheduleTests
{
    private static readonly DateOnly Today = new(2026, 3, 15);

    private readonly LoanJournal journal = new(Today);

    [Fact]
    public void TheFirstVersion_MayStartInThePast()
    {
        var borrow = journal.Borrow(1000m, Today.AddDays(-120));

        FirstChange([borrow], journal.Schedule(borrow, 100m, Month(2025, 11))).ShouldBeNull();
    }

    [Fact]
    public void ALaterVersionFromAPastMonth_ChangesThatMonth()
    {
        var borrow = journal.Borrow(1000m, Today.AddDays(-120));
        var schedule = journal.Schedule(borrow, 100m, Month(2025, 12));

        FirstChange([borrow, schedule], journal.Schedule(borrow, 200m, Month(2026, 2))).ShouldBe(Month(2026, 2));
        FirstChange([borrow, schedule], journal.Schedule(borrow, 50m, Month(2026, 1))).ShouldBe(Month(2026, 1));
    }

    [Fact]
    public void AVersionFromTheCurrentMonthOrLater_ChangesNoPastMonth()
    {
        var borrow = journal.Borrow(1000m, Today.AddDays(-120));
        var schedule = journal.Schedule(borrow, 100m, Month(2025, 12));

        FirstChange([borrow, schedule], journal.Schedule(borrow, 900m, Month(2026, 3))).ShouldBeNull();
        FirstChange([borrow, schedule], journal.Schedule(borrow, 1m, Month(2026, 8))).ShouldBeNull();
    }

    [Fact]
    public void APastVersionThatChangesNothingBelowThePrincipal_ChangesNoPastMonth()
    {
        // 100 a month from December on a principal of 200: December 100, then 200 for good. A bigger amount from February changes
        // nothing anyone sees; a smaller one from January lowers January.
        var borrow = journal.Borrow(200m, Today.AddDays(-120));
        var schedule = journal.Schedule(borrow, 100m, Month(2025, 12));

        FirstChange([borrow, schedule], journal.Schedule(borrow, 500m, Month(2026, 2))).ShouldBeNull();
        FirstChange([borrow, schedule], journal.Schedule(borrow, 500m, Month(2026, 1))).ShouldBeNull();
        FirstChange([borrow, schedule], journal.Schedule(borrow, 50m, Month(2026, 1))).ShouldBe(Month(2026, 1));
    }

    [Fact]
    public void AVersionBeforeTheSchedulesStart_ChangesItsOwnMonth()
    {
        var borrow = journal.Borrow(1000m, Today.AddDays(-120));
        var schedule = journal.Schedule(borrow, 100m, Month(2026, 2));

        FirstChange([borrow, schedule], journal.Schedule(borrow, 100m, Month(2025, 12))).ShouldBe(Month(2025, 12));
    }

    [Fact]
    public void ReversingASchedule_ChangesItsFirstPastMonth_UnlessItHasNone()
    {
        var borrow = journal.Borrow(1000m, Today.AddDays(-120));
        var past = journal.Schedule(borrow, 100m, Month(2026, 1));
        FirstChange([borrow, past], journal.Reverse(past)).ShouldBe(Month(2026, 1));

        var current = journal.Schedule(borrow, 100m, Month(2026, 3));
        FirstChange([borrow, current], journal.Reverse(current)).ShouldBeNull();

        var later = journal.Schedule(borrow, 300m, Month(2026, 3));
        FirstChange([borrow, past, later], journal.Reverse(later)).ShouldBeNull();
    }

    [Fact]
    public void ABorrowGoneWithItsSchedule_ExpectsNothing()
    {
        var borrow = journal.Borrow(1000m, Today.AddDays(-120));
        var schedule = journal.Schedule(borrow, 100m, Month(2026, 2));

        FirstChange([borrow, schedule], journal.Reverse(borrow)).ShouldBe(Month(2026, 2));
    }

    [Fact]
    public void Repayments_NeverChangeAPastPeriod()
    {
        var borrow = journal.Borrow(1000m, Today.AddDays(-120));
        var schedule = journal.Schedule(borrow, 100m, Month(2025, 12));

        FirstChange([borrow, schedule], journal.Repay(borrow, 1000m, Today.AddDays(-100))).ShouldBeNull();
    }

    [Fact]
    public void TheEarlierOfThePlansAndTheSchedules_IsReported()
    {
        var borrow = journal.Borrow(1000m, Today.AddDays(-120));
        var schedule = journal.Schedule(borrow, 100m, Month(2025, 12));
        var plans = new PlanJournal(Today);
        var plan = plans.Create(journal.Cushion, 500m, Month(2025, 12), day: -100);
        JournalEntry[] existing = [borrow, schedule, plan];
        var before = journal.Replay(existing);

        before.FirstPastPeriodChange(journal.Replay([.. existing, plans.Change(plan, 1m, Month(2026, 2)), journal.Schedule(borrow, 1m, Month(2026, 1))]))
            .ShouldBe(Month(2026, 1));
        before.FirstPastPeriodChange(journal.Replay([.. existing, plans.Change(plan, 1m, Month(2026, 1)), journal.Schedule(borrow, 1m, Month(2026, 2))]))
            .ShouldBe(Month(2026, 1));
        before.FirstPastPeriodChange(journal.Replay([.. existing, journal.Schedule(borrow, 1m, Month(2026, 2))])).ShouldBe(Month(2026, 2));
    }

    [Fact]
    public void TheComparison_IsAPureFunctionOfTheLoans()
    {
        var borrow = journal.Borrow(1000m, Today.AddDays(-120));
        var schedule = journal.Schedule(borrow, 100m, Month(2025, 12));
        var before = journal.Replay(borrow, schedule).Loans;
        var after = journal.Replay(borrow, schedule, journal.Schedule(borrow, 200m, Month(2026, 1))).Loans;

        RepaymentSchedule.FirstChangedPastMonth(before, [.. after], Month(2026, 3)).ShouldBe(Month(2026, 1));
        RepaymentSchedule.FirstChangedPastMonth(before, [.. after], Month(2026, 1)).ShouldBeNull();
        RepaymentSchedule.FirstChangedPastMonth(before, [], Month(2026, 3)).ShouldBe(Month(2025, 12));
    }

    private YearMonth? FirstChange(JournalEntry[] existing, JournalEntry added) =>
        journal.Replay(existing).FirstPastPeriodChange(journal.Replay([.. existing, added]));
}
