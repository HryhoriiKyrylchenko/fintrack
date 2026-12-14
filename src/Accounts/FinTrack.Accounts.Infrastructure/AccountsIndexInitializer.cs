using FinTrack.Shared.Infrastructure.Mongo;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FinTrack.Accounts.Infrastructure;

/// <summary>
/// The Accounts indexes (plan 2 C22), each a backstop: the ledger version already makes an owner's writes conflict.
/// <list type="bullet">
/// <item><description><c>accounts_journal</c>: (<c>ownerId</c>, <c>occurredOn</c>, <c>recordedAt</c>, <c>_id</c>), the replay order
/// (ARCHITECTURE 4.2), named <c>replay_order</c> as Budget's.</description></item>
/// </list>
/// <c>accounts_accounts</c> has no index, as <c>budget_accounts</c> has none (plan 2 step 3): an owner has few accounts, read whole with the
/// ledger version, and account names are unique without regard to case among active accounts only, which the domain checks.
/// </summary>
/// <remarks>Element names are the stored ones; the integration tests check them.</remarks>
internal sealed class AccountsIndexInitializer : IMongoIndexInitializer
{
    public async Task CreateIndexesAsync(IMongoDatabase database, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);

        await database.GetCollection<BsonDocument>(AccountsCollections.Journal).Indexes.CreateOneAsync(
            new CreateIndexModel<BsonDocument>(
                new BsonDocument { { "ownerId", 1 }, { "occurredOn", 1 }, { "recordedAt", 1 }, { "_id", 1 } },
                new CreateIndexOptions { Name = "replay_order" }),
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
