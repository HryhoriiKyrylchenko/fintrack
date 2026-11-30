using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Budget.Contracts.V1.Allocations;

/// <summary>
/// The answer to <see cref="PreviewAllocation"/> (plan 1b B16), version 1 of the contract: the proposed lines and the remainder, which
/// sum exactly to <paramref name="Amount"/>. Every amount is in the payment's currency.
/// </summary>
/// <param name="Amount">The payment, as asked.</param>
/// <param name="Lines">One per requested line, in the same order.</param>
/// <param name="Remainder">The payment minus the proposed lines, never below zero: the owner chooses where it goes (one more line).</param>
public sealed record AllocationPreviewDto(Money Amount, IReadOnlyList<AllocationPreviewLineDto> Lines, Money Remainder);

/// <summary>One proposed line (plan 1b B16): its target as asked, what it asked and what is proposed, and why it was capped.</summary>
/// <param name="PlanId">The plan, for a plan line; otherwise <c>null</c>.</param>
/// <param name="LoanId">The loan, for a loan line; otherwise <c>null</c>.</param>
/// <param name="BucketId">The bucket, for a one-time contribution; otherwise <c>null</c>.</param>
/// <param name="Unallocated">The currency of the <c>Unallocated</c> bucket, for a line to it; otherwise <c>null</c>.</param>
/// <param name="Requested">What the line asked.</param>
/// <param name="Proposed">What is proposed: from zero up to <paramref name="Requested"/>.</param>
/// <param name="CappedBy">The binding cap when <paramref name="Proposed"/> is below <paramref name="Requested"/>, otherwise <c>null</c>.</param>
public sealed record AllocationPreviewLineDto(
    Guid? PlanId,
    Guid? LoanId,
    Guid? BucketId,
    Currency? Unallocated,
    Money Requested,
    Money Proposed,
    AllocationCap? CappedBy);

/// <summary>
/// Why a line of an allocation preview was proposed below what it asked (plan 1b B16). JSON: the member's name; a copy of the domain's
/// enum with the same member names (Contracts never references Domain). When several caps bind at the same amount, the first in this
/// order is named.
/// </summary>
public enum AllocationCap
{
    /// <summary>A plan line: the plan's <c>dueNow</c> today. Paying more is a prepayment, which the command allows.</summary>
    PlanDue,

    /// <summary>A loan line: the loan's outstanding principal today.</summary>
    LoanOutstanding,

    /// <summary>A plan or bucket line: the room left under the bucket's limit today, after the earlier lines to that bucket.</summary>
    LimitRoom,

    /// <summary>What was left of the payment after the earlier lines.</summary>
    PaymentUsedUp,
}
