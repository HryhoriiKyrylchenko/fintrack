using FinTrack.Shared.Kernel.Persistence;

namespace FinTrack.Shared.Kernel.Journal;

/// <summary>
/// One entry of a context's journal (Budget's, Accounts'; ARCHITECTURE 4.2, 14.2): append-only, never changed or deleted, corrected by
/// a reversal, and replayed in <see cref="ReplayOrder"/>. Each context keeps its own closed hierarchy of entry types and its own stored
/// names; what they share is the replay order, which needs the business date besides the fields every append-only document has.
/// </summary>
public interface IJournalEntry : IAppendOnlyDocument
{
    /// <summary>The business date, chosen by the user; never after today in the owner's time zone.</summary>
    DateOnly OccurredOn { get; }
}
