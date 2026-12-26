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
/// insert-only bulk by a unique key, a bulk that only adds what stored documents lack, or a plain insert).
/// Each document changes atomically; a bulk as a whole does not.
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
    /// Returns the documents whose key was already stored, so not written; after such a second run also those the
    /// first run inserted.
    /// </summary>
    public async Task<IReadOnlyList<TDocument>> InsertMissingAsync(IReadOnlyCollection<TDocument> documents, Func<TDocument, FilterDefinition<TDocument>> keyOf, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(keyOf);

        if (documents.Count == 0)
        {
            return [];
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

        BulkWriteResult<TDocument> result;
        try
        {
            result = await typed.BulkWriteAsync(writes, options, cancellationToken).ConfigureAwait(false);
        }
        catch (MongoBulkWriteException<TDocument> exception) when (exception.WriteErrors.All(error => error.Category == ServerErrorCategory.DuplicateKey))
        {
            // Another writer inserted some of the keys in between; now those upserts match and change nothing.
            result = await typed.BulkWriteAsync(writes, options, cancellationToken).ConfigureAwait(false);
        }

        var inserted = result.Upserts.Select(upsert => upsert.Index).ToHashSet();
        return [.. documents.Where((_, index) => !inserted.Contains(index))];
    }

    /// <summary>
    /// Adds to each stored document what it lacks of the one in <paramref name="documents"/> with the same key
    /// (<paramref name="keyOf"/>), and never changes a value it holds. Two elements take part, both named by the
    /// caller; every other element, the id included, stays as it is:
    /// <list type="bullet">
    /// <item><description><paramref name="valuesElement"/>, a document of name to value: names without a stored value are
    /// added, a stored value always wins;</description></item>
    /// <item><description><paramref name="absentElement"/>, an optional array of names known to have no value: the union of
    /// both, without every name that now has a value, sorted; the element is absent when nothing is left.</description></item>
    /// </list>
    /// Never inserts. The key must have a unique index. Each document is changed by one atomic update that computes the
    /// result from the document as it is stored at that moment, so concurrent fills and repeats lose nothing; with
    /// fills that hold the same values, their order does not matter. The bulk is not atomic: after a failure some
    /// documents are filled, and a repeat completes the rest.
    /// </summary>
    public async Task FillMissingAsync(
        IReadOnlyCollection<TDocument> documents,
        Func<TDocument, FilterDefinition<TDocument>> keyOf,
        string valuesElement,
        string absentElement,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(keyOf);
        ArgumentException.ThrowIfNullOrWhiteSpace(valuesElement);
        ArgumentException.ThrowIfNullOrWhiteSpace(absentElement);

        if (documents.Count == 0)
        {
            return;
        }

        var serializer = BsonSerializer.LookupSerializer<TDocument>();
        var writes = documents
            .Select(document => (WriteModel<TDocument>)new UpdateOneModel<TDocument>(
                keyOf(document),
                FillPipeline(document.ToBsonDocument(serializer), valuesElement, absentElement))
            {
                IsUpsert = false,
            })
            .ToList();

        await typed.BulkWriteAsync(writes, new BulkWriteOptions { IsOrdered = false }, cancellationToken).ConfigureAwait(false);
    }

    // The values first, then the names without a value, which reads the values just merged. What comes from the document
    // goes in as a literal, so nothing in it can be read as an expression or a field path.
    private static UpdateDefinition<TDocument> FillPipeline(BsonDocument document, string valuesElement, string absentElement)
    {
        var values = new BsonDocument("$literal", document[valuesElement]);
        var absent = new BsonDocument("$literal", document.GetValue(absentElement, new BsonArray()));

        var mergedValues = new BsonDocument("$mergeObjects", new BsonArray { values, $"${valuesElement}" });
        var namesWithAValue = new BsonDocument("$map", new BsonDocument
        {
            { "input", new BsonDocument("$objectToArray", $"${valuesElement}") },
            { "in", "$$this.k" },
        });
        var everyAbsent = new BsonDocument("$setUnion", new BsonArray
        {
            new BsonDocument("$ifNull", new BsonArray { $"${absentElement}", new BsonArray() }),
            absent,
        });
        var stillAbsent = new BsonDocument("$sortArray", new BsonDocument
        {
            { "input", new BsonDocument("$setDifference", new BsonArray { everyAbsent, namesWithAValue }) },
            { "sortBy", 1 },
        });
        var absentOrNothing = new BsonDocument("$let", new BsonDocument
        {
            { "vars", new BsonDocument("names", stillAbsent) },
            { "in", new BsonDocument("$cond", new BsonArray { new BsonDocument("$eq", new BsonArray { "$$names", new BsonArray() }), "$$REMOVE", "$$names" }) },
        });

        return new BsonDocumentStagePipelineDefinition<TDocument, TDocument>(
        [
            new BsonDocument("$set", new BsonDocument(valuesElement, mergedValues)),
            new BsonDocument("$set", new BsonDocument(absentElement, absentOrNothing)),
        ]);
    }

    /// <summary>
    /// Stores <paramref name="document"/> as the one document that matches <paramref name="key"/>: a
    /// new one with the document's <c>Id</c>, or the existing one with every field replaced except its
    /// <c>Id</c>; a stored optional field that the document leaves out is removed. The key must have a unique
    /// index; two writers racing to insert the same key end with one document.
    /// </summary>
    public async Task UpsertAsync(FilterDefinition<TDocument> key, TDocument document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(document);

        var stored = document.ToBsonDocument(BsonSerializer.LookupSerializer<TDocument>());
        var fields = new BsonDocument(stored.Where(element => element.Name != IdElement));

        // The whole document, as a literal, with the stored id when there is one. A "$set" of the fields would keep a
        // stored optional field that the new document does not have.
        var id = new BsonDocument("$ifNull", new BsonArray { $"${IdElement}", new BsonDocument("$literal", stored[IdElement]) });
        UpdateDefinition<TDocument> update = new BsonDocumentStagePipelineDefinition<TDocument, TDocument>(
        [
            new BsonDocument("$replaceWith", new BsonDocument("$mergeObjects", new BsonArray
            {
                new BsonDocument("$literal", fields),
                new BsonDocument(IdElement, id),
            })),
        ]);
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
