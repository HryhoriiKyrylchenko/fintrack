namespace FinTrack.Shared.Kernel.Ledger;

/// <summary>
/// What <see cref="JournalWritePath{TEntry, TState}"/> asks of a context's loaded state: one consistent read of the owner's documents, with
/// the ledger version they belong to.
/// </summary>
/// <typeparam name="TEntry">The context's base type of its entries.</typeparam>
public interface IJournalWriteState<out TEntry>
    where TEntry : class
{
    /// <summary>The ledger version the documents belong to; the expected version of the commit.</summary>
    long Version { get; }

    /// <summary>The owner's entry with <paramref name="id"/>, or <c>null</c>.</summary>
    TEntry? FindEntry(Guid id);

    /// <summary>How many of the owner's entries have <paramref name="groupId"/>; 0 when no command has used it.</summary>
    int GroupSize(Guid groupId);
}
