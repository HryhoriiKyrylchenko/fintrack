using FinTrack.Shared.Kernel.Monetary;
using FluentResults;
using Mediator;

namespace FinTrack.Budget.Contracts.V1.Allocations;

/// <summary>
/// The proposed split of one payment across plans, loans and buckets (ARCHITECTURE 4.7, plan 1b B16), version 1 of the contract.
/// <c>POST /api/v1/allocations/preview</c> with this as the body: a read, nothing is written. Each line gets the least of what it asks,
/// its own cap (a plan's <c>dueNow</c>, a loan's outstanding principal), the room under its bucket's limit today (shared by the lines to
/// one bucket, in order; a loan line uses none) and what is left of the payment, in the given order; the rest is the remainder. The same
/// input and journal always give the same answer, and the lines and the remainder sum exactly to <paramref name="Amount"/> (invariant 9).
/// The caps are proposals: <c>POST /api/v1/allocations</c> writes the lines the owner confirms.
/// </summary>
/// <remarks>
/// <para>
/// With <paramref name="Mode"/> <see cref="AllocationMode.Automatic"/> (plan 2 C15) the lines are the owner's fixed lines, possibly none, and
/// the preview adds lines for what they leave, from the buckets' priorities: active buckets with a priority in the payment's currency, the
/// lowest value first, never the source. Per priority: their plans' shortfalls (oldest unsettled month first), the open loans they lent
/// (oldest first), then their plans' dues for the current month; a plan line within its bucket's room. A plan or loan with a fixed line is
/// left as the owner fixed it (a <c>loansOfBucketId</c> line fixes every open loan of that lender). When buckets of one priority want more at
/// one stage than what is left, the answer has an <see cref="AllocationPreviewDto.Ask"/> and nothing more is proposed. At most
/// <see cref="MaxLines"/> lines, the fixed ones included; the rest stays in the remainder.
/// </para>
/// <para>
/// In both modes <see cref="AllocationPreviewDto.Preselected"/> says where the owner's <c>remainderPolicy</c> would put the remainder.
/// </para>
/// <para>
/// The source is at most one of <paramref name="FromBucketId"/> and <paramref name="FromUnallocated"/>; with neither, the payment is new
/// money from outside. Figures are for today in the owner's time zone.
/// </para>
/// <para>
/// Failures, in this order: 400 <c>validation.failed</c> for the shape
/// (<c>lines</c>: 1 to 50, in <c>Automatic</c> 0 to 50, rules <c>NotEmptyValidator</c> and <c>TooManyLines</c>; a line without exactly one target, rule
/// <c>ExactlyOneTarget</c> at <c>lines[i]</c>; both sources, rule <c>AtMostOneTarget</c> at <c>fromBucketId</c>; an empty ID,
/// <c>NotEqualValidator</c>; an unknown <c>mode</c>, <c>EnumValidator</c>. Over HTTP an unknown <c>mode</c> and <c>lines</c> that are absent or
/// <c>null</c> do not get that far: the body cannot be read, rule <c>JsonFormat</c>; <c>EnumValidator</c> and the refusal of <c>null</c> lines
/// answer mediator callers); <c>settings.not_found</c> (404) before the owner's first setup; <c>money.amount_not_positive</c> (400) for the amount or a line not above zero; <c>bucket.currency_mismatch</c>
/// (422) for a line in another currency than the amount; <c>allocation.duplicate_line</c> (400) for a target named twice (the same plan,
/// loan, bucket or <c>Unallocated</c> bucket, by its currency or its ID; a plan and its bucket are two targets; a <c>loansOfBucketId</c>
/// line is its own target and also every open loan of that lender, so it collides with a line to one of those loans or with a second
/// line to the same lender); the source: <c>bucket.not_found</c> (404),
/// <c>bucket.archived</c>, <c>bucket.currency_mismatch</c> (422); then each line in order: <c>plan.not_found</c>, <c>loan.not_found</c>,
/// <c>bucket.not_found</c> (404, also for a <c>loansOfBucketId</c> that is not a bucket of the owner), <c>loan.closed</c>,
/// <c>bucket.archived</c>, <c>bucket.currency_mismatch</c>, <c>repayment.from_lender</c>
/// (the loan's lender, or the <c>loansOfBucketId</c> lender, is the source), <c>transfer.same_bucket</c> (the line's bucket is the source)
/// (422 each); last,
/// <c>bucket.insufficient_funds</c> (422, parameter <c>date</c>: today) when a savings source does not hold the amount today.
/// </para>
/// </remarks>
/// <param name="Amount">The payment, above zero.</param>
/// <param name="Lines">The lines in the order they are filled: 1 to 50 (0 to 50 in <see cref="AllocationMode.Automatic"/>), each with exactly one target and an amount in the payment's currency.</param>
/// <param name="FromBucketId">The bucket the payment comes from, or <c>null</c>.</param>
/// <param name="FromUnallocated">The currency whose <c>Unallocated</c> bucket the payment comes from, or <c>null</c>.</param>
/// <param name="Mode"><see cref="AllocationMode.Manual"/> by default: only the given lines.</param>
public sealed record PreviewAllocation(
    Money Amount,
    IReadOnlyList<PreviewAllocationLine> Lines,
    Guid? FromBucketId = null,
    Currency? FromUnallocated = null,
    AllocationMode Mode = AllocationMode.Manual) : IQuery<Result<AllocationPreviewDto>>
{
    /// <summary>The most lines one allocation may have.</summary>
    public const int MaxLines = 50;
}

/// <summary>Who chooses the lines of a <see cref="PreviewAllocation"/> (plan 2 C15). JSON: the member's name.</summary>
public enum AllocationMode
{
    /// <summary>The owner: only the given lines are proposed.</summary>
    Manual,

    /// <summary>The owner's fixed lines, possibly none, then lines planned from the buckets' priorities for the rest.</summary>
    Automatic,
}

/// <summary>
/// One requested line of <see cref="PreviewAllocation"/>: exactly one of five targets and what it asks. A line to
/// <paramref name="LoansOfBucketId"/> (plan 2 C13) asks to repay all open loans of one lender in proportion to their outstanding
/// principals: the answer lists each loan's share (<see cref="AllocationPreviewLineDto.Loans"/>), and the owner confirms the shares
/// above zero as ordinary loan lines of <c>POST /api/v1/allocations</c>.
/// </summary>
/// <param name="Amount">What the line asks, above zero, in the payment's currency.</param>
/// <param name="PlanId">A contribution plan (the money goes to its bucket, linked to the plan), or <c>null</c>.</param>
/// <param name="LoanId">A loan to repay (the ID of its borrow), or <c>null</c>.</param>
/// <param name="BucketId">A bucket for a one-time contribution, or <c>null</c>.</param>
/// <param name="Unallocated">The currency whose <c>Unallocated</c> bucket receives the money, or <c>null</c>.</param>
/// <param name="LoansOfBucketId">A lender bucket: repay all its open loans in proportion to what is outstanding on each, or <c>null</c>.</param>
public sealed record PreviewAllocationLine(
    Money Amount,
    Guid? PlanId = null,
    Guid? LoanId = null,
    Guid? BucketId = null,
    Currency? Unallocated = null,
    Guid? LoansOfBucketId = null);
