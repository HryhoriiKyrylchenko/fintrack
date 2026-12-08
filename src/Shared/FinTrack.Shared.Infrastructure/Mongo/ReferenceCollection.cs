using FinTrack.Shared.Kernel.Persistence;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;

namespace FinTrack.Shared.Infrastructure.Mongo;

/// <summary>What all reference-data collections share.</summary>
public static class ReferenceCollection
{
    /// <summary>The prefix of every reference-data collection, and of no other collection.</summary>
    public const string NamePrefix = "ref_";
}

/// <summary>
/// A collection of reference data shared by all owners, for example FX rates (ARCHITECTURE 2.2,
/// plan 1a D8). It is the second documented exception to owner scoping (2.3): its reads and writes
/// have no owner filter, so it accepts only collections named <c>ref_…</c> and only types that are
/// not owner documents. Owner data is never stored here, and <see cref="OwnerScopedCollection{TDocument}"/>
/// refuses <c>ref_</c> collections in turn.
/// </summary>
/// <remarks>
/// Reference documents are written by the system, not by commands, so they are not part of a
/// ledger commit: every write here is outside any transaction (an upsert by a unique key, an
/// insert-only bulk by a unique key, or a plain insert).
/// </remarks>
/// <typeparam name="TDocument">The stored type.</typeparam>
public sealed class ReferenceCollection<TDocument>
    where TDocument : class, IReferenceDocument
{
    private const string IdElement = "_id";

    private readonly IMongoCollection<TDocument> typed;

    /// <summary>Opens <paramref name="collectionName"/>, which must start with <see cref="ReferenceCollection.NamePrefix"/>.</summary>
    /// <exception cref="ArgumentException">The name does not start with <see cref="ReferenceCollection.NamePrefix"/>.</exception>
    /// <exception cref="InvalidOperationException"><typeparamref name="TDocument"/> is an owner document (a bug).</exception>
    public ReferenceCollection(IMongoDatabase database, string collectionName)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentException.ThrowIfNullOrWhiteSpace(collectionName);

        if (!collectionName.StartsWith(ReferenceCollection.NamePrefix, StringComparison.Ordinal))
        {
            throw new ArgumentException($"A reference-data collection name starts with '{ReferenceCollection.NamePrefix}'.", nameof(collectionName));
        }

        if (typeof(IDocument).IsAssignableFrom(typeof(TDocument)))
        {
            throw new InvalidOperationException($"{typeof(TDocument).Name} is an owner document; owner data is never reference data.");
        }

        // The format must be known before the driver looks up the serializer of TDocument.
        MongoSerialization.Register();
        TDocument.RegisterMapping();
        typed = database.GetCollection<TDocument>(collectionName);
    }

    /// <summary>The first document that matches <paramref name="filter"/> in the order of <paramref name="sort"/>, or <c>null</c>.</summary>
    public async Task<TDocument?> FindFirstAsync(FilterDefinition<TDocument> filter, SortDefinition<TDocument> sort, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(sort);

        return await typed.Find(filter).Sort(sort).Limit(1).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Every document that matches <paramref name="filter"/>, in the order of <paramref name="sort"/>.</summary>
    public async Task<IReadOnlyList<TDocument>> FindManyAsync(FilterDefinition<TDocument> filter, SortDefinition<TDocument> sort, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(sort);

        return await typed.Find(filter).Sort(sort).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sets only <paramref name="fields"/> (element name to stored value) on the document that matches
    /// <paramref name="key"/>, leaving every other field as it is. Never inserts: when no document matches,
    /// nothing is written. The key must have a unique index, so at most one document changes.
    /// </summary>
    public async Task SetAsync(FilterDefinition<TDocument> key, BsonDocument fields, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(fields);

        if (fields.Contains(IdElement))
        {
            throw new ArgumentException("The id of a stored document never changes.", nameof(fields));
        }

        var update = new BsonDocumentUpdateDefinition<TDocument>(new BsonDocument("$set", fields));
        await typed.UpdateOneAsync(key, update, new UpdateOptions { IsUpsert = false }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Stores <paramref name="document"/> as a new document (for documents without a natural unique key).</summary>
    public async Task InsertAsync(TDocument document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);

        await typed.InsertOneAsync(document, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Stores each of <paramref name="documents"/> whose key (<paramref name="keyOf"/>) matches no stored
    /// document, and leaves every document already stored under a key exactly as it is: one unordered bulk
    /// write of upserts that only set fields on insert. The key must have a unique index. When another writer
    /// inserts one of the keys between the lookup and the insert, the bulk is run once more, and then matches it.
    /// </summary>
    public async Task InsertMissingAsync(IReadOnlyCollection<TDocument> documents, Func<TDocument, FilterDefinition<TDocument>> keyOf, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(keyOf);

        if (documents.Count == 0)
        {
            return;
        }

        var serializer = BsonSerializer.LookupSerializer<TDocument>();
        var writes = documents
            .Select(document => (WriteModel<TDocument>)new UpdateOneModel<TDocument>(
                keyOf(document),
                new BsonDocumentUpdateDefinition<TDocument>(new BsonDocument("$setOnInsert", document.ToBsonDocument(serializer))))
            {
                IsUpsert = true,
            })
            .ToList();
        var options = new BulkWriteOptions { IsOrdered = false };

        try
        {
            await typed.BulkWriteAsync(writes, options, cancellationToken).ConfigureAwait(false);
        }
        catch (MongoBulkWriteException<TDocument> exception) when (exception.WriteErrors.All(error => error.Category == ServerErrorCategory.DuplicateKey))
        {
            // Another writer inserted some of the keys in between; now those upserts match and change nothing.
            await typed.BulkWriteAsync(writes, options, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Stores <paramref name="document"/> as the one document that matches <paramref name="key"/>: a
    /// new one with the document's <c>Id</c>, or the existing one with every field replaced except its
    /// <c>Id</c>. The key must have a unique index; two writers racing to insert the same key end with
    /// one document.
    /// </summary>
    public async Task UpsertAsync(FilterDefinition<TDocument> key, TDocument document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(document);

        var stored = document.ToBsonDocument(BsonSerializer.LookupSerializer<TDocument>());
        var fields = new BsonDocument(stored.Where(element => element.Name != IdElement));
        var update = new BsonDocumentUpdateDefinition<TDocument>(new BsonDocument
        {
            { "$set", fields },
            { "$setOnInsert", new BsonDocument(IdElement, stored[IdElement]) },
        });
        var options = new UpdateOptions { IsUpsert = true };

        try
        {
            await typed.UpdateOneAsync(key, update, options, cancellationToken).ConfigureAwait(false);
        }
        catch (MongoWriteException exception) when (exception.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            // Another writer inserted the same key in between; now the update matches it.
            await typed.UpdateOneAsync(key, update, options, cancellationToken).ConfigureAwait(false);
        }
    }
}
