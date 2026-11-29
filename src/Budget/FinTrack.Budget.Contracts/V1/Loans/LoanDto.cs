using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Time;

namespace FinTrack.Budget.Contracts.V1.Loans;

/// <summary>
/// One loan (ARCHITECTURE 4.4, plan 1b B19), version 1 of the contract: money borrowed from a savings bucket of the owner
/// with the obligation to return it. Derived from its <c>Borrow</c>, the effective <c>Repayment</c>s and its repayment plan;
/// every amount is in the lender's currency.
/// </summary>
/// <param name="Id">The loan's ID: the ID of the <c>Borrow</c> entry that opened it (the journal's <c>loanId</c>).</param>
/// <param name="LenderBucketId">The savings bucket the money was borrowed from.</param>
/// <param name="ToBucketId">The bucket the money went to, or <c>null</c> when it left the app.</param>
/// <param name="Principal">What was borrowed, above zero.</param>
/// <param name="BorrowedOn">The borrow's business date.</param>
/// <param name="Repaid">The sum of the repayments that count (reversed ones do not); never above <paramref name="Principal"/>.</param>
/// <param name="Outstanding"><paramref name="Principal"/> − <paramref name="Repaid"/>: what is still owed to the lender; never below zero.</param>
/// <param name="Status"><c>Open</c> while something is outstanding, <c>Closed</c> once nothing is.</param>
/// <param name="ClosedOn">The business date of the repayment that closed the loan; <c>null</c> while it is open.</param>
/// <param name="Note">The borrow's note, or <c>null</c>.</param>
/// <param name="RepaymentPlan">
/// How fast the owner means to repay (plan 1b B13), or <c>null</c> while the loan has none. A closed loan keeps it, never behind.
/// Added in plan 1b step 12 (V1 grows additively, B18).
/// </param>
public sealed record LoanDto(
    Guid Id,
    Guid LenderBucketId,
    Guid? ToBucketId,
    Money Principal,
    DateOnly BorrowedOn,
    Money Repaid,
    Money Outstanding,
    LoanStatus Status,
    DateOnly? ClosedOn,
    string? Note,
    RepaymentPlanDto? RepaymentPlan = null);

/// <summary>
/// A loan's repayment plan as it stands this month (ARCHITECTURE 4.4, plan 1b B13, B19), version 1 of the contract. A plan is a list
/// of versions, each a monthly amount from a month on; it has no end, pause or waiver of its own: the principal is the obligation, the
/// plan only says how fast. Every amount is in the lender's currency.
/// </summary>
/// <param name="Amount">The monthly amount in force this month (the version with the latest start at or before it), or, when the plan starts later, its first monthly amount.</param>
/// <param name="From">The month the plan starts: its earliest version's month.</param>
/// <param name="ExpectedByNow">
/// What the plan expects repaid by the end of this month: the monthly amounts from <paramref name="From"/> through this month (this
/// month included), never above the principal; zero before <paramref name="From"/>.
/// </param>
/// <param name="Behind"><paramref name="ExpectedByNow"/> minus what was repaid, or zero when that is not above zero (repaid ahead, or the loan is closed).</param>
public sealed record RepaymentPlanDto(Money Amount, YearMonth From, Money ExpectedByNow, Money Behind);

/// <summary>Whether a loan still has principal outstanding. JSON: the member's name. A copy of the domain's enum with the same member names.</summary>
public enum LoanStatus
{
    /// <summary>Principal is outstanding.</summary>
    Open,

    /// <summary>Fully repaid; stays in history. A reversed repayment reopens it.</summary>
    Closed,
}
