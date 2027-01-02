using FinTrack.Shared.Kernel.Persistence;

namespace FinTrack.Shared.Kernel.Ledger;

/// <summary>What <see cref="JournalWritePath{TEntry, TState}"/> needs to know of a journal entry, whatever its context.</summary>
/// <typeparam name="TEntry">The context's base type of its entries.</typeparam>
public interface IJournalWriteEntry<in TEntry> : IAppendOnlyDocument
{
    /// <summary>Links the entries that one command writes together (plan 1b B15); <c>null</c> for an entry written alone.</summary>
    Guid? GroupId { get; }

    /// <summary>
    /// Whether <paramref name="other"/> is the same entry in everything except <see cref="IAppendOnlyDocument.RecordedAt"/>, its group
    /// included: what a repeated command would write (invariant 13).
    /// </summary>
    bool HasSameContent(TEntry other);
}
