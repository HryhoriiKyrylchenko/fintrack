using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;

namespace FinTrack.Budget.Application;

/// <summary>One page of the journal, as read by <see cref="BudgetStateLoader.LoadJournalPageAsync"/>: everything from one point in time.</summary>
/// <param name="Bucket">The bucket the filter names, or <c>null</c> when it names none or the owner has no such bucket.</param>
/// <param name="Entries">The entries of the page, newest first.</param>
/// <param name="HasMore">Whether more entries match the filter after the last one of the page.</param>
/// <param name="EntriesById">
/// By ID: the entries of the page, the entries with the loan's and the plan's ID of the filter (when the owner has them), and every entry
/// that one of these refers to, directly or through another one.
/// </param>
/// <param name="ReversedBy">The ID of the reversal of each reversed entry of the page, by the reversed entry's ID, whatever the reversal's date.</param>
public sealed record JournalPage(
    Bucket? Bucket,
    IReadOnlyList<JournalEntry> Entries,
    bool HasMore,
    IReadOnlyDictionary<Guid, JournalEntry> EntriesById,
    IReadOnlyDictionary<Guid, Guid> ReversedBy);
