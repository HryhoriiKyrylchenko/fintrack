using FinTrack.Budget.Domain.Plans;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Time;
using static FinTrack.Budget.Domain.Tests.State.LimitJournal;

namespace FinTrack.Budget.Domain.Tests.State;

/// <summary>
/// The period table of a plan under its bucket's limit (plan 1b B12, B19, step 13): a month the cap brought to zero is
/// <see cref="PlanPeriodState.CappedByLimit"/>, a partly capped month gets its payment state, and a capped month after the current one
/// is still <see cref="PlanPeriodState.Future"/>. Today is 15 June 2026. Invented numbers only.
/// </summary>
public class PlanPeriodTableLimitTests
{
    private static readonly YearMonth March = Month(2026, 3);

    private readonly LimitJournal journal = new(new DateOnly(2026, 6, 15));

    [Fact]
    public void AMonthTheCapBroughtToZero_IsCappedByLimit_ButAFutureOneStaysFuture()
    {
        var plan = journal.Plan(journal.Cushion, 100m, March, Month(2026, 7), new DateOnly(2026, 2, 20));

        var state = journal.Replay(
            plan,
            journal.Limit(journal.Cushion, 200m, new DateOnly(2026, 2, 1)),
            journal.Deposit(journal.Cushion, 200m, new DateOnly(2026, 3, 10)));

        Periods(state, plan.PlanId).Select(row => (row.Month, row.Accrued.Amount, row.State)).ShouldBe(
        [
            (March, 100m, PlanPeriodState.Unpaid),
            (Month(2026, 4), 0m, PlanPeriodState.CappedByLimit),
            (Month(2026, 5), 0m, PlanPeriodState.CappedByLimit),
            (Month(2026, 6), 0m, PlanPeriodState.CappedByLimit),
            (Month(2026, 7), 0m, PlanPeriodState.Future),
        ]);
    }

    [Fact]
    public void APartlyCappedMonth_GetsItsPaymentState()
    {
        var plan = journal.Plan(journal.Cushion, 100m, March, on: new DateOnly(2026, 2, 20));

        // Room: March 250, then 250 - 200 = 50 a month; 200 linked to the plan settles March, April and May.
        var state = journal.Replay(
            plan,
            journal.Limit(journal.Cushion, 250m, new DateOnly(2026, 2, 1)),
            journal.Deposit(journal.Cushion, 200m, new DateOnly(2026, 3, 10), plan));

        Periods(state, plan.PlanId).Select(row => (row.Accrued.Amount, row.Settled.Amount, row.State)).ShouldBe(
        [
            (100m, 100m, PlanPeriodState.Paid),
            (50m, 50m, PlanPeriodState.Paid),
            (50m, 50m, PlanPeriodState.Paid),
            (50m, 0m, PlanPeriodState.Unpaid),
        ]);
    }

    private static IReadOnlyList<PlanPeriodRow> Periods(BudgetState state, PlanId planId) =>
        PlanSchedule.Periods(state.FindPlan(planId)!, state.CurrentMonth);
}
