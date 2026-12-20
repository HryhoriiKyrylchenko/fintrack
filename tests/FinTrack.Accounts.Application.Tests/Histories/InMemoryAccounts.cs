using System.Reflection;
using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Persistence;
using FinTrack.Shared.Kernel.Results;
using FluentResults;

namespace FinTrack.Accounts.Application.Tests.Histories;

/// <summary>
/// One owner's Accounts data kept in memory, acting as both the ledger and the store, so the real handlers run against it unchanged. It
/// behaves like the MongoDB adapter where the handlers can tell: a commit needs the expected version, an ID that exists already is a
/// conflict (the unique <c>_id</c>), a mutable document is stored with the next version (as the real store stamps it) and replaced only when
/// the version it was read with still matches, and the journal is read in replay order. (The Accounts counterpart of Budget's
/// <c>InMemoryBudget</c>.) A document of another owner in a commit is a bug in a handler and throws, as the real store's owner filter would
/// never let it through.
/// </summary>
internal sealed class InMemoryAccounts(OwnerId? owner = null) : ILedger, IAccountsStore
{
    private readonly List<AccountsJournalEntry> journal = [];
    private readonly List<Account> accounts = [];

    public long Version { get; private set; }

    public IReadOnlyList<AccountsJournalEntry> Journal => journal;

    public IReadOnlyList<Account> Accounts => accounts;

    public OwnerId Owner { get; } = owner ?? FakeOwnerContext.Owner;

    public Task<long> GetVersionAsync(LedgerName ledger, CancellationToken cancellationToken) => Task.FromResult(Version);

    public Task<Result<LedgerCommitted>> CommitAsync(LedgerCommit commit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commit);
        if (commit.Ledger != AccountsLedger.Name
            || commit.Appends.Any(entry => entry.OwnerId != Owner)
            || commit.Saves.Any(document => document.OwnerId != Owner))
        {
            throw new InvalidOperationException("A commit to another ledger, or with a document of another owner.");
        }

        var reusedId = commit.Appends.Any(entry => journal.Exists(stored => stored.Id == entry.Id))
            || commit.Saves.Any(document => document.Version == 0 && accounts.Exists(account => account.Id == document.Id));
        var staleReplace = commit.Saves.Any(document => document.Version > 0 && accounts.Find(account => account.Id == document.Id)?.Version != document.Version);
        if (commit.ExpectedVersion != Version || reusedId || staleReplace)
        {
            return Task.FromResult(Result.Fail<LedgerCommitted>(AppError.Conflict(ErrorCodes.ConcurrencyConflict)));
        }

        journal.AddRange(commit.Appends.Cast<AccountsJournalEntry>());
        foreach (var document in commit.Saves)
        {
            var account = document as Account ?? throw new InvalidOperationException($"Unexpected document {document.GetType().Name}.");
            var position = accounts.FindIndex(stored => stored.Id == account.Id);
            var stamped = NextVersion(account);
            if (position < 0)
            {
                accounts.Add(stamped);
            }
            else
            {
                accounts[position] = stamped;
            }
        }

        Version++;
        return Task.FromResult(Result.Ok(new LedgerCommitted(Version, AlreadyHandled: false)));
    }

    public Task<IReadOnlyList<Account>> GetAccountsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Account>>([.. accounts]);

    public Task<IReadOnlyList<AccountsJournalEntry>> GetJournalAsync(CancellationToken cancellationToken) => Task.FromResult(ReplayOrder.Sort(journal));

    // The real store writes version + 1 and the read returns it; the domain objects themselves never change, so the copy is made through
    // the private constructor, as the database mapping does.
    private static T NextVersion<T>(T document)
        where T : class, IMutableDocument
    {
        var constructor = typeof(T).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var arguments = constructor.GetParameters()
            .Select(parameter => parameter.Name == "version"
                ? document.Version + 1
                : typeof(T).GetProperties().Single(property => string.Equals(property.Name, parameter.Name, StringComparison.OrdinalIgnoreCase)).GetValue(document))
            .ToArray();
        return (T)constructor.Invoke(arguments);
    }
}
