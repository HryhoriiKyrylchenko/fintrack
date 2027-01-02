using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Settings;
using FinTrack.Budget.Domain.State;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Results;
using FluentResults;

namespace FinTrack.Budget.Application;

/// <summary>
/// The one place that reads Budget's state for a command or a query (ARCHITECTURE 2.3): the ledger
/// version first, then the documents. A command commits against <see cref="BudgetSnapshot.Version"/>,
/// so a write that lands after the read makes the commit fail instead of passing on stale data.
/// </summary>
/// <remarks>
/// Settings, buckets and journal are separate reads, so a commit can land between them: the journal
/// could then hold an entry for a bucket the list did not have yet. To return one consistent
/// state, the loader reads the version again after the documents. Every commit raises the version in
/// the same transaction as its documents, so an unchanged version means no commit landed in between.
/// When it changed, the loader reads again, at most <see cref="MaxAttempts"/> times, and then fails with
/// <c>concurrency.conflict</c> (a command is retried by the pipeline; a query answers 409). A page of the journal is several reads too,
/// and is read the same way. Some of them run at the same time, to save round trips; that is safe because all of them start after the
/// first reading of the version and have completed before the second.
/// </remarks>
public sealed class BudgetStateLoader(ILedger ledger, IBudgetStore store)
{
    /// <summary>How many times the loader reads before it reports a conflict.</summary>
    public const int MaxAttempts = 3;

    /// <summary>Reads the version, then the owner's documents, then the version again; one consistent state or a conflict.</summary>
    public Task<Result<BudgetSnapshot>> LoadAsync(CancellationToken cancellationToken) =>
        ReadAtOneVersionAsync(
            async version =>
            {
                var settings = await store.GetSettingsAsync(cancellationToken).ConfigureAwait(false);
                var buckets = await store.GetBucketsAsync(cancellationToken).ConfigureAwait(false);
                var journal = await store.GetJournalAsync(cancellationToken).ConfigureAwait(false);
                return new BudgetSnapshot(version, settings, buckets, journal);
            },
            cancellationToken);

    /// <summary>
    /// Reads one page of the journal, at most <paramref name="limit"/> entries (<see cref="IBudgetStore.GetJournalPageAsync"/>), with what
    /// its entries refer to and their reversals, between two equal readings of the version; one consistent page or a conflict. The whole
    /// journal is not read.
    /// </summary>
    public Task<Result<JournalPage>> LoadJournalPageAsync(JournalFilter filter, ReplayPosition? after, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        return ReadAtOneVersionAsync(_ => ReadJournalPageAsync(filter, after, limit, cancellationToken), cancellationToken);
    }

    private async Task<Result<TState>> ReadAtOneVersionAsync<TState>(Func<long, Task<TState>> readAsync, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var version = await ledger.GetVersionAsync(BudgetLedger.Name, cancellationToken).ConfigureAwait(false);
            var state = await readAsync(version).ConfigureAwait(false);

            if (await ledger.GetVersionAsync(BudgetLedger.Name, cancellationToken).ConfigureAwait(false) == version)
            {
                return Result.Ok(state);
            }
        }

        return Result.Fail<TState>(AppError.Conflict(ErrorCodes.ConcurrencyConflict));
    }

    // Reads that do not need each other's answer run at the same time. The version check holds only if none of them outlives this method, so
    // Task.WhenAll waits for all of them, also when one fails. Every read started beside a running one is an async method of this class: it
    // reports any failure through its task and never throws past the running one.
    private async Task<JournalPage> ReadJournalPageAsync(JournalFilter filter, ReplayPosition? after, int limit, CancellationToken cancellationToken)
    {
        // One more than the page shows tells whether another page follows.
        var pageRead = store.GetJournalPageAsync(filter, after, limit + 1, cancellationToken);
        var bucketRead = ReadBucketAsync(filter.BucketId, cancellationToken);
        await Task.WhenAll(pageRead, bucketRead).ConfigureAwait(false);

        var read = await pageRead.ConfigureAwait(false);
        IReadOnlyList<JournalEntry> entries = [.. read.Take(limit)];

        var referredRead = ReadReferredEntriesAsync(filter, entries, cancellationToken);
        var reversalsRead = ReadReversalsAsync(entries, cancellationToken);
        await Task.WhenAll(referredRead, reversalsRead).ConfigureAwait(false);

        return new JournalPage(
            await bucketRead.ConfigureAwait(false),
            entries,
            HasMore: read.Count > limit,
            await referredRead.ConfigureAwait(false),
            await reversalsRead.ConfigureAwait(false));
    }

    // The bucket the filter names, or null when it names none or the owner has no such bucket.
    private async Task<Bucket?> ReadBucketAsync(Guid? bucketId, CancellationToken cancellationToken)
    {
        if (bucketId is not { } id)
        {
            return null;
        }

        var buckets = await store.GetBucketsAsync(cancellationToken).ConfigureAwait(false);
        return buckets.FirstOrDefault(bucket => bucket.Id == id);
    }

    // The ID of the reversal of each reversed entry of the page, by the reversed entry's ID.
    private async Task<Dictionary<Guid, Guid>> ReadReversalsAsync(IReadOnlyList<JournalEntry> page, CancellationToken cancellationToken)
    {
        // A reversal cannot be reversed, so only the other entries can have one.
        List<Guid> reversible = [.. page.Where(entry => entry is not Reversal).Select(entry => entry.Id)];
        if (reversible.Count == 0)
        {
            return [];
        }

        var reversals = await store.GetReversalsOfAsync(reversible, cancellationToken).ConfigureAwait(false);
        return reversals.ToDictionary(reversal => reversal.ReversedEntryId.Value, reversal => reversal.Id);
    }

    // The page's entries by ID, with the ones the filter names and the ones any of them refers to. A pause change refers to its pause, and
    // that to its plan, so the read repeats until nothing new is referred to: twice at most for the page's own entries.
    private async Task<Dictionary<Guid, JournalEntry>> ReadReferredEntriesAsync(JournalFilter filter, IReadOnlyList<JournalEntry> page, CancellationToken cancellationToken)
    {
        var byId = page.ToDictionary(entry => entry.Id);
        List<Guid?> wanted = [filter.LoanId, filter.PlanId, .. page.Select(JournalContractMapping.ReferenceOf)];
        while (true)
        {
            List<Guid> missing = [.. wanted.OfType<Guid>().Where(id => !byId.ContainsKey(id)).Distinct()];
            if (missing.Count == 0)
            {
                return byId;
            }

            var found = await store.GetEntriesAsync(missing, cancellationToken).ConfigureAwait(false);
            foreach (var entry in found)
            {
                byId.Add(entry.Id, entry);
            }

            // Only what was just found can refer to something new; an ID that has no entry is not asked for again.
            wanted = [.. found.Select(JournalContractMapping.ReferenceOf)];
        }
    }
}

/// <summary>Budget's state for one owner, as read by <see cref="BudgetStateLoader"/>: all documents from one point in time.</summary>
/// <param name="Version">The ledger version the documents belong to; the expected version of a commit.</param>
/// <param name="Settings">The owner's settings, or <c>null</c> before the first save.</param>
/// <param name="Buckets">All of the owner's buckets, archived ones included.</param>
/// <param name="Journal">The owner's journal, in replay order.</param>
public sealed record BudgetSnapshot(long Version, OwnerSettings? Settings, IReadOnlyList<Bucket> Buckets, IReadOnlyList<JournalEntry> Journal) : IJournalWriteState<JournalEntry>
{
    private BudgetState? state;

    /// <summary>
    /// The state from replaying <see cref="Journal"/> for <paramref name="today"/> (plan 1b B20): today in the owner's
    /// time zone, which the handler computes from the clock and the settings. Replayed on first use and kept for that day.
    /// </summary>
    public BudgetState StateAsOf(DateOnly today)
    {
        if (state is not { } replayed || replayed.Today != today)
        {
            state = BudgetState.Replay(Buckets, Journal, today);
        }

        return state;
    }

    /// <summary>
    /// The state on <paramref name="asOf"/>, as known today (plan 2 C6): the journal entries dated on or before that day, and every reversal
    /// whatever its own date, replayed by the one state builder. A reversal dated after <paramref name="asOf"/> of an entry dated on or
    /// before it therefore applies: the entry counts as if it never happened (ARCHITECTURE 4.2). Not kept: the caller reads it once.
    /// <see cref="BudgetState.Today"/> of the result is <paramref name="asOf"/>.
    /// </summary>
    public BudgetState StateOn(DateOnly asOf) =>
        BudgetState.Replay(Buckets, Journal.Where(entry => entry is Reversal || entry.OccurredOn <= asOf), asOf);

    /// <summary>The owner's bucket with <paramref name="id"/>, or <c>null</c>.</summary>
    public Bucket? FindBucket(Guid id) => Buckets.FirstOrDefault(bucket => bucket.Id == id);

    /// <summary>The owner's <c>Unallocated</c> bucket of <paramref name="currency"/>, or <c>null</c> before its first use.</summary>
    public Bucket? FindUnallocated(Shared.Kernel.Monetary.Currency currency) =>
        Buckets.FirstOrDefault(bucket => bucket.SystemRole == BucketSystemRole.Unallocated && bucket.Currency == currency);

    /// <summary>The owner's entry with <paramref name="id"/>, or <c>null</c>.</summary>
    public JournalEntry? FindEntry(Guid id) => Journal.FirstOrDefault(entry => entry.Id == id);

    /// <summary>The owner's entries with <paramref name="groupId"/> (written by one command, plan 1b B15), possibly none.</summary>
    public IReadOnlyList<JournalEntry> FindGroup(Guid groupId) => [.. Journal.Where(entry => entry.GroupId == groupId)];

    /// <inheritdoc />
    public int GroupSize(Guid groupId) => FindGroup(groupId).Count;
}
