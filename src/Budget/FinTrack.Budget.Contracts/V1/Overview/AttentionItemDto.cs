using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Contracts.V1.Overview;

/// <summary>
/// One thing that needs the owner's attention (plan 1b B19), version 1 of the contract. Only active buckets have items. The
/// overview lists them by kind (the order of <see cref="AttentionKind"/>), then oldest <paramref name="Since"/> first; items equal
/// in both keep the order their plans or loans were created in.
/// </summary>
/// <param name="Kind">What is wrong or worth a look.</param>
/// <param name="BucketId">The bucket concerned: the plan's bucket, or the loan's lender.</param>
/// <param name="PlanId">The plan of a <c>PlanShortfall</c> or <c>LimitReached</c> item; <c>null</c> for <c>RepaymentBehind</c>.</param>
/// <param name="LoanId">The loan of a <c>RepaymentBehind</c> item; <c>null</c> for the others.</param>
/// <param name="Amount">
/// In the bucket's currency: the plan's shortfall (<c>PlanShortfall</c>); what the loan is overdue, counting months before the
/// current one only (<c>RepaymentBehind</c>); the limit in force (<c>LimitReached</c>).
/// </param>
/// <param name="Since">
/// The month it began: the oldest month before the current one not fully settled (<c>PlanShortfall</c>); the first month whose
/// installment is not covered (<c>RepaymentBehind</c>); the month from which the bucket has been at its limit without a break
/// (<c>LimitReached</c>).
/// </param>
public sealed record AttentionItemDto(AttentionKind Kind, Guid BucketId, Guid? PlanId, Guid? LoanId, Money Amount, YearMonth Since);

/// <summary>What an <see cref="AttentionItemDto"/> is about (plan 1b B19). JSON: the member's name. The member order is the list's order.</summary>
public enum AttentionKind
{
    /// <summary>A plan has months before the current one that are not fully settled; its shortfall, ended plans included.</summary>
    PlanShortfall,

    /// <summary>A loan's repayment plan expected more repaid by the end of last month than was repaid.</summary>
    RepaymentBehind,

    /// <summary>A bucket is at its limit and a plan that has not ended still saves into it: the goal is reached, consider ending the plan.</summary>
    LimitReached,
}
