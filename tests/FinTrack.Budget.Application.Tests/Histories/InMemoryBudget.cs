using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Tests.Journal;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Settings;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Results;
using FluentResults;

namespace FinTrack.Budget.Application.Tests.Histories;

/// <summary>
/// One owner's Budget kept in memory, acting as both the ledger and the store, so the real handlers run
/// against it unchanged. It behaves like the MongoDB adapter where the handlers can tell: a commit needs
/// the expected version, an ID that exists already is a conflict (the unique <c>_id</c>), a mutable
/// document is stored with the next version (as the real store stamps it) and replaced only when the
/// version it was read with still matches, and the journal is read in replay order.
/// </summary>
internal sealed class InMemoryBudget : ILedger, IBudgetStore
{
    private readonly List<JournalEntry> journal = [];
    private readonly List<Bucket> buckets = [];
    private OwnerSettings? settings;

    public InMemoryBudget() => Accounts = new AccountsSide(budget: () => new BudgetStateLoader(this, this));

    public long Version { get; private set; }

    public IReadOnlyList<JournalEntry> Journal => journal;

    public IReadOnlyList<Bucket> Buckets => buckets;

    /// <summary>
    /// The owner's Accounts context beside this Budget (plan 2 C22): its own ledger and store, and the sender that answers
    /// <c>GetAccountBalancesOn</c> with the real Accounts handler and <c>GetOwnerSettings</c> with Budget's real handler on this Budget.
    /// </summary>
    public AccountsSide Accounts { get; }

    public Task<long> GetVersionAsync(LedgerName ledger, CancellationToken cancellationToken) => Task.FromResult(Version);

    public Task<Result<LedgerCommitted>> CommitAsync(LedgerCommit commit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commit);

        if (commit.Ledger != BudgetLedger.Name)
        {
            throw new InvalidOperationException($"A commit to the ledger {commit.Ledger} reached the Budget side.");
        }

        var reusedId = commit.Appends.Any(entry => journal.Exists(stored => stored.Id == entry.Id))
            || commit.Saves.Any(document => document.Version == 0 && (buckets.Exists(bucket => bucket.Id == document.Id) || settings?.Id == document.Id));
        var staleReplace = commit.Saves.Any(document => document.Version > 0
            && StoredVersion(document.Id) != document.Version);
        if (commit.ExpectedVersion != Version || reusedId || staleReplace)
        {
            return Task.FromResult(Result.Fail<LedgerCommitted>(AppError.Conflict(ErrorCodes.ConcurrencyConflict)));
        }

        journal.AddRange(commit.Appends.Cast<JournalEntry>());
        foreach (var document in commit.Saves)
        {
            switch (document)
            {
                case Bucket bucket:
                    var position = buckets.FindIndex(stored => stored.Id == bucket.Id);
                    var stamped = NextVersion(bucket, Version);
                    if (position < 0)
                    {
                        buckets.Add(stamped);
                    }
                    else
                    {
                        buckets[position] = stamped;
                    }

                    break;
                case OwnerSettings saved:
                    settings = NextVersion(saved, Version);
                    break;
                default:
                    throw new InvalidOperationException($"Unexpected document {document.GetType().Name}.");
            }
        }

        Version++;
        return Task.FromResult(Result.Ok(new LedgerCommitted(Version, AlreadyHandled: false)));
    }

    private long? StoredVersion(Guid id) =>
        buckets.Find(bucket => bucket.Id == id)?.Version ?? (settings?.Id == id ? settings.Version : null);

    // The real store writes version + 1 and the read returns it; the domain objects themselves never change,
    // so the copy is made through the private constructor, as the database mapping does. A first save stamps CreatedAt (the real store does), one second later per commit.
    private static T NextVersion<T>(T document, long commitNumber)
        where T : class, Shared.Kernel.Persistence.IMutableDocument
    {
        var constructor = typeof(T).GetConstructors(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Single();
        var arguments = constructor.GetParameters()
            .Select(parameter => parameter.Name == "version"
                ? document.Version + 1
                : parameter.Name == "createdAt" && document.CreatedAt == default
                    ? DateTimeOffset.UnixEpoch.AddSeconds(commitNumber + 1)
                : typeof(T).GetProperties().Single(property => string.Equals(property.Name, parameter.Name, StringComparison.OrdinalIgnoreCase)).GetValue(document))
            .ToArray();
        return (T)constructor.Invoke(arguments);
    }

    public Task<OwnerSettings?> GetSettingsAsync(CancellationToken cancellationToken) => Task.FromResult(settings);

    // Newest first: a store promises no order, so a handler that needs creation order has to sort.
    public Task<IReadOnlyList<Bucket>> GetBucketsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Bucket>>([.. Enumerable.Reverse(buckets)]);

    public Task<IReadOnlyList<JournalEntry>> GetJournalAsync(CancellationToken cancellationToken) => Task.FromResult(ReplayOrder.Sort(journal));

    public Task<IReadOnlyList<JournalEntry>> GetJournalPageAsync(JournalFilter filter, ReplayPosition? after, int limit, CancellationToken cancellationToken) =>
        Task.FromResult(InMemoryJournal.Page(journal, filter, after, limit));

    public Task<IReadOnlyList<JournalEntry>> GetEntriesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        Task.FromResult(InMemoryJournal.Entries(journal, ids));

    public Task<IReadOnlyList<Reversal>> GetReversalsOfAsync(IReadOnlyCollection<Guid> entryIds, CancellationToken cancellationToken) =>
        Task.FromResult(InMemoryJournal.ReversalsOf(journal, entryIds));
}
