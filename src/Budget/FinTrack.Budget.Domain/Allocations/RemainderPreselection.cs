using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Loans;
using FinTrack.Budget.Domain.Plans;
using FinTrack.Budget.Domain.Settings;
using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Budget.Domain.Allocations;

/// <summary>
/// Where the owner's <see cref="RemainderPolicy"/> would put the rest of a payment (plan 2 C14): a pure, deterministic suggestion that
/// changes neither the lines nor the remainder. Two buckets sharing the best priority give no suggestion, never an arbitrary choice.
/// </summary>
public static class RemainderPreselection
{
    /// <summary>The target and amount for <paramref name="remainder"/>, or <c>null</c> when there is none.</summary>
    /// <param name="policy">The owner's policy.</param>
    /// <param name="remainder">What the lines left of the payment.</param>
    /// <param name="buckets">The buckets that may receive money, each with a priority and what the lines left of its room; their order does not matter.</param>
    /// <param name="loans">The loans that may be repaid, oldest first, each with what the lines left of it.</param>
    public static PreselectedRemainder? Choose(
        RemainderPolicy policy, Money remainder, IReadOnlyList<RemainderBucket> buckets, IReadOnlyList<LoanBalance> loans)
    {
        ArgumentNullException.ThrowIfNull(remainder);
        ArgumentNullException.ThrowIfNull(buckets);
        ArgumentNullException.ThrowIfNull(loans);
        if (remainder.Amount <= 0m)
        {
            return null;
        }

        switch (policy)
        {
            case RemainderPolicy.Ask:
                return null;
            case RemainderPolicy.ExtraDeposit:
                return Best(buckets.Where(HasRoom)) is { } bucket
                    ? new PreselectedRemainder(PlanId: null, LoanId: null, bucket.BucketId, Least(remainder, bucket.Room))
                    : null;
            case RemainderPolicy.RepayLoan:
                return loans.FirstOrDefault(loan => loan.Outstanding.Amount > 0m) is { } oldest
                    ? new PreselectedRemainder(PlanId: null, oldest.LoanId, BucketId: null, Least(remainder, oldest.Outstanding))
                    : null;
            case RemainderPolicy.Prepay:
                return Best(buckets.Where(candidate => HasRoom(candidate) && candidate.PrepayablePlan is not null)) is { } saver
                    ? new PreselectedRemainder(saver.PrepayablePlan!.PlanId, LoanId: null, BucketId: null, Least(Least(remainder, saver.Room), saver.PrepayablePlan.Left))
                    : null;
            default:
                throw new ArgumentOutOfRangeException(nameof(policy), policy, "Unknown remainder policy.");
        }
    }

    private static bool HasRoom(RemainderBucket bucket) => bucket.Room is not { Amount: <= 0m };

    // The bucket with the best priority, or null when there is none or two share it.
    private static RemainderBucket? Best(IEnumerable<RemainderBucket> candidates)
    {
        var best = candidates.GroupBy(bucket => bucket.Priority).OrderBy(group => group.Key).FirstOrDefault()?.ToList();
        return best is [var only] ? only : null;
    }

    private static Money Least(Money amount, Money? cap) => cap is not null && cap < amount ? cap : amount;
}

/// <summary>A bucket the rest of a payment may go to.</summary>
/// <param name="BucketId">The bucket.</param>
/// <param name="Priority">Its priority: compared by value only, a lower one first.</param>
/// <param name="Room">What the lines left of the room under its limit, at least zero, or <c>null</c> without a limit.</param>
/// <param name="PrepayablePlan">Its oldest plan that a prepayment can still settle something of, or <c>null</c>.</param>
public sealed record RemainderBucket(BucketId BucketId, int Priority, Money? Room, PrepayablePlan? PrepayablePlan);

/// <summary>A plan that still accrues after the current month and is not paid through its end.</summary>
/// <param name="PlanId">The plan.</param>
/// <param name="Left">What the lines left to settle through its end, above zero, or <c>null</c> without a known end (<see cref="PlanSchedule.LeftToSettle"/>).</param>
public sealed record PrepayablePlan(PlanId PlanId, Money? Left);

/// <summary>A suggested place for the rest of a payment: exactly one target.</summary>
/// <param name="PlanId">The plan to prepay, or <c>null</c>.</param>
/// <param name="LoanId">The loan to repay, or <c>null</c>.</param>
/// <param name="BucketId">The bucket for a one-time contribution, or <c>null</c>.</param>
/// <param name="Amount">Above zero, at most the remainder and what the target can take.</param>
public sealed record PreselectedRemainder(PlanId? PlanId, LoanId? LoanId, BucketId? BucketId, Money Amount);
