using FinTrack.Budget.Domain.Journal;

namespace FinTrack.Budget.Application.Journal;

/// <summary>
/// Which entries a page of the journal shows (plan 2 C19). An entry must pass every part that is set; <c>null</c> means that part does not
/// filter. The dates are the entry's own. For a <see cref="Reversal"/> the bucket, the loan, the plan and the types are those of the entry
/// it cancels, whatever that entry's date.
/// </summary>
/// <param name="BucketId">
/// Entries that touch the bucket: they move its money (either side of a transfer, a borrow or a repayment), or define one of its plans or
/// its limit, or the repayment plan of a loan it lent.
/// </param>
/// <param name="LoanId">The loan's borrow, its repayments and its repayment-plan versions.</param>
/// <param name="PlanId">The plan's creation, its changes, pauses and their changes, its waivers, and the deposits and transfers linked to it.</param>
/// <param name="From">Entries with a business date on or after this day.</param>
/// <param name="To">Entries with a business date on or before this day.</param>
/// <param name="Types">
/// Entries of these types, named by their Domain classes; an empty set matches nothing. With <see cref="Reversal"/> in the set every
/// reversal passes this part, whatever it cancels.
/// </param>
public sealed record JournalFilter(
    Guid? BucketId = null,
    Guid? LoanId = null,
    Guid? PlanId = null,
    DateOnly? From = null,
    DateOnly? To = null,
    IReadOnlySet<Type>? Types = null);
