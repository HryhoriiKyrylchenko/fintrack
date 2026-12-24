using FinTrack.Shared.Kernel.Monetary;

namespace FinTrack.Budget.Contracts.V1.Allocations;

/// <summary>
/// The answer to <see cref="PreviewAllocation"/> (plan 1b B16; plan 2 C14, C15), version 1 of the contract: the proposed lines and the
/// remainder, which sum exactly to <paramref name="Amount"/>. Every amount is in the payment's currency.
/// </summary>
/// <param name="Amount">The payment, as asked.</param>
/// <param name="Lines">One per requested line, in the same order; in <see cref="AllocationMode.Automatic"/>, then the planned lines (a
/// plan or a loan each), in the order they were filled. A planned line asks exactly what it is given, so its <c>cappedBy</c> is <c>null</c>.</param>
/// <param name="Remainder">The payment minus the proposed lines, never below zero: the owner chooses where it goes (one more line).</param>
/// <param name="Ask">In <see cref="AllocationMode.Automatic"/>, the tie that stopped the planner: only the owner can order these targets.
/// Otherwise <c>null</c>, as always in <see cref="AllocationMode.Manual"/>.</param>
/// <param name="Preselected">In both modes, where the owner's <c>remainderPolicy</c> would put the remainder (plan 2 C14); a suggestion that
/// changes neither <paramref name="Lines"/> nor <paramref name="Remainder"/>. <c>null</c> when nothing remains, when there is an
/// <paramref name="Ask"/>, when the policy is <c>Ask</c>, or when the policy finds no target (none has room or is open, or two buckets
/// share the best priority).</param>
public sealed record AllocationPreviewDto(
    Money Amount,
    IReadOnlyList<AllocationPreviewLineDto> Lines,
    Money Remainder,
    AllocationAskDto? Ask = null,
    AllocationPreselectedDto? Preselected = null);

/// <summary>
/// A tie in an automatic allocation (plan 2 C15): two or more buckets of one priority still want more at one stage than what is left, so
/// nothing is proposed at that stage or after it, and what is left is the remainder.
/// </summary>
/// <remarks>
/// To answer, preview again in <see cref="AllocationMode.Automatic"/> with fixed lines: every line proposed so far keeps its place and
/// amount, and the targets share only the <see cref="AllocationPreviewDto.Remainder"/>, in the owner's order. Each takes the least of its
/// <c>amount</c> and what is left of the remainder: added to its line when it has one (a plan whose shortfall is served), otherwise as a
/// new line; a target that gets nothing has no line. The lines then sum to the payment, so the same tie is not asked again.
/// </remarks>
/// <param name="Priority">The priority the buckets share.</param>
/// <param name="Stage">The stage they tie at.</param>
/// <param name="Targets">The tied targets, in the order of the stage (<see cref="AllocationStage"/>), of two buckets or more.</param>
public sealed record AllocationAskDto(int Priority, AllocationStage Stage, IReadOnlyList<AllocationAskTargetDto> Targets);

/// <summary>One target of an <see cref="AllocationAskDto"/>: a plan or a loan.</summary>
/// <param name="PlanId">The plan, at the stages <see cref="AllocationStage.Shortfall"/> and <see cref="AllocationStage.Due"/>; otherwise <c>null</c>.</param>
/// <param name="LoanId">The loan, at the stage <see cref="AllocationStage.Loan"/>; otherwise <c>null</c>.</param>
/// <param name="BucketId">The plan's bucket, or the loan's lender.</param>
/// <param name="Amount">What it still wants at that stage, above zero, within the room left under its bucket's limit.</param>
public sealed record AllocationAskTargetDto(Guid? PlanId, Guid? LoanId, Guid BucketId, Money Amount);

/// <summary>
/// Where the owner's <c>remainderPolicy</c> would put the remainder of a preview (plan 2 C14): exactly one target. When that target already
/// has a line, it means: add the amount to that line. A loan that is only a share of a <c>loansOfBucketId</c> line gets it on its own line of
/// <c>AllocatePayment</c>, never on the lender line of another preview, which would split it over all the loans again.
/// </summary>
/// <param name="PlanId">Policy <c>Prepay</c>: the oldest plan that still accrues after the current month and is not paid through its end, of the bucket with
/// the best priority that has such a plan and room left; otherwise <c>null</c>.</param>
/// <param name="LoanId">Policy <c>RepayLoan</c>: the oldest loan still open after the lines, whatever its lender's priority; otherwise <c>null</c>.</param>
/// <param name="BucketId">Policy <c>ExtraDeposit</c>: the bucket with the best priority and room left (an <c>Unallocated</c> bucket too is named by
/// its ID); otherwise <c>null</c>.</param>
/// <param name="Amount">Above zero: the remainder, or less when the bucket's room, the loan's outstanding principal or what a plan with a known end
/// can still settle through that end is less after the lines.</param>
public sealed record AllocationPreselectedDto(Guid? PlanId, Guid? LoanId, Guid? BucketId, Money Amount);

/// <summary>
/// The stages in which an automatic allocation serves the buckets of one priority, in this order (plan 2 C15): debts before dues. JSON: the
/// member's name; a copy of the domain's enum with the same member names (Contracts never references Domain).
/// </summary>
public enum AllocationStage
{
    /// <summary>What their plans still lack for the months before the current one, the oldest unsettled month first.</summary>
    Shortfall,

    /// <summary>The open loans they lent, oldest first.</summary>
    Loan,

    /// <summary>What their plans have due for the current month (<c>dueNow</c> minus the shortfall).</summary>
    Due,
}

/// <summary>One proposed line (plan 1b B16): its target as asked, what it asked and what is proposed, and why it was capped.</summary>
/// <param name="PlanId">The plan, for a plan line; otherwise <c>null</c>.</param>
/// <param name="LoanId">The loan, for a loan line; otherwise <c>null</c>.</param>
/// <param name="BucketId">The bucket, for a one-time contribution; otherwise <c>null</c>.</param>
/// <param name="Unallocated">The currency of the <c>Unallocated</c> bucket, for a line to it; otherwise <c>null</c>.</param>
/// <param name="Requested">What the line asked.</param>
/// <param name="Proposed">What is proposed: from zero up to <paramref name="Requested"/>.</param>
/// <param name="CappedBy">The binding cap when <paramref name="Proposed"/> is below <paramref name="Requested"/>, otherwise <c>null</c>.</param>
/// <param name="LoansOfBucketId">The lender, for a line that asked to repay all of a bucket's loans (plan 2 C13); otherwise <c>null</c>.
/// For such a line <paramref name="Requested"/>, <paramref name="Proposed"/> and <paramref name="CappedBy"/> are the line's as a whole
/// (the cap <see cref="AllocationCap.LoanOutstanding"/> is the lender's total outstanding).</param>
/// <param name="Loans">For a line to <paramref name="LoansOfBucketId"/>: one item per open loan of the lender, largest outstanding
/// principal first (at equal outstanding, in the order the loans were borrowed), with its share of <paramref name="Proposed"/>, possibly
/// zero; empty when the lender has no open loan. <c>null</c> for every other kind of line.</param>
public sealed record AllocationPreviewLineDto(
    Guid? PlanId,
    Guid? LoanId,
    Guid? BucketId,
    Currency? Unallocated,
    Money Requested,
    Money Proposed,
    AllocationCap? CappedBy,
    Guid? LoansOfBucketId = null,
    IReadOnlyList<AllocationPreviewLoanDto>? Loans = null);

/// <summary>One loan's share of a <c>loansOfBucketId</c> line of an allocation preview (plan 2 C13).</summary>
/// <param name="LoanId">The loan (the ID of its borrow).</param>
/// <param name="Proposed">Its share of the line's proposed amount, from zero up to its outstanding principal; the shares sum exactly to
/// <see cref="AllocationPreviewLineDto.Proposed"/>. To confirm, send each share above zero as a loan line of <c>POST /api/v1/allocations</c>.</param>
public sealed record AllocationPreviewLoanDto(Guid LoanId, Money Proposed);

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
