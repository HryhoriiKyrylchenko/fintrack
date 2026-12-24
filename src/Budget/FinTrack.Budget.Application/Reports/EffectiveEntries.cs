using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.State;

namespace FinTrack.Budget.Application.Reports;

/// <summary>The entries the reports read movements from (ARCHITECTURE 4.2, plan 2 C6).</summary>
internal static class EffectiveEntries
{
    /// <summary>The entries that count: not reversed and never a reversal, resolved over the whole journal whatever the reversal's date.</summary>
    public static IEnumerable<JournalEntry> Effective(this BudgetSnapshot snapshot)
    {
        var reversed = BudgetState.ReversedEntryIds(snapshot.Journal);
        return snapshot.Journal.Where(entry => entry is not Reversal && !reversed.Contains(entry.Id));
    }
}
