using FinTrack.Budget.Contracts.V1.Overview;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Application.Overview;

/// <summary>
/// Builds the overview's "needs attention" list (plan 1b B19, step 13) from the replayed state: a pure function of the state and
/// the buckets the overview shows, so it is tested without storage.
/// </summary>
/// <remarks>
/// <para>
/// Items come only from the active buckets given. <c>PlanShortfall</c>: one per plan with a shortfall (ended plans too), since the
/// oldest month before the current one that is not fully settled. <c>RepaymentBehind</c>: one per open loan that is overdue
/// (<see cref="RepaymentSchedule.Overdue"/>), at its lender. <c>LimitReached</c>: one per plan that has not ended on a bucket at its
/// limit, since the month the bucket has been at it without a break (<see cref="BudgetState.LimitReachedSince"/>).
/// </para>
/// <para>
/// Order: by kind (the order of <see cref="AttentionKind"/>), then <c>since</c> oldest first; ties keep the replay order of the plans
/// or loans (LINQ's ordering is stable, and there is no ID tie-break).
/// </para>
/// </remarks>
public static class AttentionList
{
    /// <summary>The items for <paramref name="activeBuckets"/> in <paramref name="state"/>'s current month, in the documented order.</summary>
    public static IReadOnlyList<AttentionItemDto> Build(BudgetState state, IReadOnlySet<BucketId> activeBuckets)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(activeBuckets);

        var items = new List<AttentionItemDto>();
        var month = state.CurrentMonth;

        foreach (var plan in state.Plans.Where(plan => activeBuckets.Contains(plan.BucketId)))
        {
            var standing = state.StandingOf(plan);
            if (standing.Shortfall.Amount > 0m)
            {
                items.Add(new AttentionItemDto(AttentionKind.PlanShortfall, plan.BucketId.Value, plan.PlanId.Value, LoanId: null, standing.Shortfall, OldestUnsettled(standing, month)));
            }
        }

        foreach (var loan in state.Loans.Where(loan => loan.Status == LoanStatus.Open && activeBuckets.Contains(loan.LenderBucketId)))
        {
            if (RepaymentSchedule.Overdue(loan, month) is { } overdue)
            {
                items.Add(new AttentionItemDto(AttentionKind.RepaymentBehind, loan.LenderBucketId.Value, PlanId: null, loan.LoanId.Value, overdue.Amount, overdue.Since));
            }
        }

        foreach (var plan in state.Plans.Where(plan => activeBuckets.Contains(plan.BucketId)))
        {
            if (state.StandingOf(plan).Status != PlanStatus.Ended
                && state.LimitOn(plan.BucketId, state.Today) is { } limit
                && state.BalanceOf(plan.BucketId).NetContributed >= limit)
            {
                var since = state.LimitReachedSince(plan.BucketId)
                    ?? throw new InvalidOperationException("A bucket at its limit has no day it reached it (a bug).");
                items.Add(new AttentionItemDto(AttentionKind.LimitReached, plan.BucketId.Value, plan.PlanId.Value, LoanId: null, limit, YearMonth.FromDate(since)));
            }
        }

        return [.. items.OrderBy(item => item.Kind).ThenBy(item => item.Since)];
    }

    // The oldest month before the current one that is not fully settled: credit settles oldest first, so every month from it on is unpaid.
    // The standing's periods run only through the current month (or an earlier end), never through a far projection.
    private static YearMonth OldestUnsettled(PlanStanding standing, YearMonth currentMonth) =>
        standing.Periods
            .Where(row => row.Month < currentMonth && row.Settled < row.Accrued)
            .Select(row => (YearMonth?)row.Month)
            .FirstOrDefault()
        ?? throw new InvalidOperationException("A plan with a shortfall has no unsettled month before the current one (a bug).");
}
