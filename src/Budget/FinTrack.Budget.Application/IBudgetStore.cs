using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Settings;
using FinTrack.Shared.Kernel.Journal;

namespace FinTrack.Budget.Application;

/// <summary>
/// Reads Budget's stored documents for the current owner. Implemented in Budget.Infrastructure on
/// the owner-scoped collections; writes never go through here, only through <c>ILedger</c>.
/// Use it only through <see cref="BudgetStateLoader"/>, which reads the ledger version first.
/// </summary>
/// <remarks>
/// The loader runs some reads at the same time, so an implementation allows that. The loader reads the version again once the returned
/// tasks have completed, so a read leaves nothing running when its task completes, also when it fails.
/// </remarks>
public interface IBudgetStore
{
    /// <summary>The owner's settings, or <c>null</c> before they are saved for the first time.</summary>
    Task<OwnerSettings?> GetSettingsAsync(CancellationToken cancellationToken);

    /// <summary>All of the owner's buckets, archived ones included, in no particular order.</summary>
    Task<IReadOnlyList<Bucket>> GetBucketsAsync(CancellationToken cancellationToken);

    /// <summary>The owner's whole journal, in replay order (<see cref="ReplayOrder"/>).</summary>
    Task<IReadOnlyList<JournalEntry>> GetJournalAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The first <paramref name="limit"/> of the owner's entries that match <paramref name="filter"/>, newest first (the reverse of
    /// <see cref="ReplayOrder"/>), starting right after <paramref name="after"/> (only entries before it in the replay order), or with the
    /// newest entry when it is <c>null</c>. Returns the page only, never the whole journal.
    /// </summary>
    Task<IReadOnlyList<JournalEntry>> GetJournalPageAsync(JournalFilter filter, ReplayPosition? after, int limit, CancellationToken cancellationToken);

    /// <summary>The owner's entries with one of <paramref name="ids"/>, in no particular order; an ID the owner has no entry with is left out.</summary>
    Task<IReadOnlyList<JournalEntry>> GetEntriesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>The owner's reversals of the entries with <paramref name="entryIds"/>, whatever their dates, in no particular order.</summary>
    Task<IReadOnlyList<Reversal>> GetReversalsOfAsync(IReadOnlyCollection<Guid> entryIds, CancellationToken cancellationToken);
}
