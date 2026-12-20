using FinTrack.Accounts.Application;
using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Kernel.Persistence;
using FinTrack.Shared.Kernel.Time;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FinTrack.Accounts.Infrastructure;

/// <summary>Reads the Accounts documents through the owner-scoped collections, so every read is limited to the current owner.</summary>
internal sealed class MongoAccountsStore(IMongoDatabase database, IOwnerContext owner, IClock clock) : IAccountsStore
{
    // The replay order (ARCHITECTURE 4.2) as stored: "occurredOn" is yyyy-MM-dd text, which sorts by date; "_id" is a standard UUID,
    // compared by its bytes like ReplayOrder.CompareIds. The index "replay_order" serves it.
    private static readonly SortDefinition<AccountsJournalEntry> ReplaySort =
        new BsonDocumentSortDefinition<AccountsJournalEntry>(new BsonDocument { { "occurredOn", 1 }, { "recordedAt", 1 }, { "_id", 1 } });

    public async Task<IReadOnlyList<Account>> GetAccountsAsync(CancellationToken cancellationToken)
    {
        var accounts = new MutableCollection<Account>(database, AccountsCollections.Accounts, owner, clock);
        return await accounts.FindAsync(FilterDefinition<Account>.Empty, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AccountsJournalEntry>> GetJournalAsync(CancellationToken cancellationToken)
    {
        var journal = new AppendOnlyCollection<AccountsJournalEntry>(database, AccountsCollections.Journal, owner);
        return await journal.FindAsync(FilterDefinition<AccountsJournalEntry>.Empty, ReplaySort, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
