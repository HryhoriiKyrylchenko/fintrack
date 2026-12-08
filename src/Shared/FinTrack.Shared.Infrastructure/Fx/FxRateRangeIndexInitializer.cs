using FinTrack.Shared.Infrastructure.Mongo;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FinTrack.Shared.Infrastructure.Fx;

/// <summary>
/// <c>ref_fx_rate_ranges</c>: (<c>base</c>, <c>from</c>), for the query of the ranges that overlap a window
/// of dates. Not unique: ranges may overlap and two fetches may record the same one.
/// </summary>
internal sealed class FxRateRangeIndexInitializer : IMongoIndexInitializer
{
    public Task CreateIndexesAsync(IMongoDatabase database, CancellationToken cancellationToken) =>
        CreateIndexAsync(database, FxRateRange.CollectionName, cancellationToken);

    /// <summary>Creates the index on <paramref name="collectionName"/>; tests use their own collections.</summary>
    internal static async Task CreateIndexAsync(IMongoDatabase database, string collectionName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);

        await database.GetCollection<BsonDocument>(collectionName).Indexes.CreateOneAsync(
            new CreateIndexModel<BsonDocument>(
                new BsonDocument { { "base", 1 }, { "from", 1 } },
                new CreateIndexOptions { Name = "base_from" }),
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
