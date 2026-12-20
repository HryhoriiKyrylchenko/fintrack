using FinTrack.Accounts.Infrastructure;
using FinTrack.Budget.Infrastructure;
using FinTrack.Shared.Kernel.Ids;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FinTrack.Tools.Migrate.AccountsFromBudget;

/// <summary>
/// Everything the migration needs of one owner, as raw BSON exactly as stored (plan 2 C23): Budget's head and documents, and what the
/// Accounts collections already hold for the owner. Read under the owner's ID only.
/// </summary>
internal sealed record OwnerDocuments(
    OwnerId Owner,
    BsonDocument? BudgetHead,
    IReadOnlyList<BsonDocument> Settings,
    IReadOnlyList<BsonDocument> Buckets,
    IReadOnlyList<BsonDocument> BudgetJournal,
    IReadOnlyList<BsonDocument> BudgetAccounts,
    BsonDocument? AccountsHead,
    IReadOnlyList<BsonDocument> TargetAccounts,
    IReadOnlyList<BsonDocument> TargetJournal)
{
    /// <summary>Budget's ledger version as read; 0 without a head.</summary>
    public long BudgetVersion => BudgetHead?[MigrationCollections.VersionElement].ToInt64() ?? 0;

    /// <summary>
    /// Reads the owner's documents between two reads of both heads (CLAUDE.md rule 7, as <c>BudgetStateLoader</c> does): unchanged heads
    /// mean no commit landed in between. Returns <c>null</c> when a head kept changing for <paramref name="maxAttempts"/> reads (the app
    /// is running; it must be stopped first).
    /// </summary>
    public static async Task<OwnerDocuments?> ReadAsync(IMongoDatabase database, OwnerId owner, CancellationToken cancellationToken, int maxAttempts = 3)
    {
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var budgetHead = await HeadAsync(database, MigrationCollections.BudgetHeads, owner, cancellationToken).ConfigureAwait(false);
            var accountsHead = await HeadAsync(database, MigrationCollections.AccountsHeads, owner, cancellationToken).ConfigureAwait(false);

            var documents = new OwnerDocuments(
                owner,
                budgetHead,
                await FindAsync(database, BudgetCollections.Settings, owner, cancellationToken).ConfigureAwait(false),
                await FindAsync(database, BudgetCollections.Buckets, owner, cancellationToken).ConfigureAwait(false),
                await FindAsync(database, BudgetCollections.Journal, owner, cancellationToken).ConfigureAwait(false),
                await FindAsync(database, MigrationCollections.BudgetAccounts, owner, cancellationToken).ConfigureAwait(false),
                accountsHead,
                await FindAsync(database, AccountsCollections.Accounts, owner, cancellationToken).ConfigureAwait(false),
                await FindAsync(database, AccountsCollections.Journal, owner, cancellationToken).ConfigureAwait(false));

            var budgetAgain = await HeadAsync(database, MigrationCollections.BudgetHeads, owner, cancellationToken).ConfigureAwait(false);
            var accountsAgain = await HeadAsync(database, MigrationCollections.AccountsHeads, owner, cancellationToken).ConfigureAwait(false);
            if (RawDocuments.SameBytes(budgetHead, budgetAgain) && RawDocuments.SameBytes(accountsHead, accountsAgain))
            {
                return documents;
            }
        }

        return null;
    }

    /// <summary>The owner's documents of <paramref name="collection"/>, ordered by <c>_id</c>.</summary>
    public static async Task<IReadOnlyList<BsonDocument>> FindAsync(IMongoDatabase database, string collection, OwnerId owner, CancellationToken cancellationToken) =>
        await database.GetCollection<BsonDocument>(collection)
            .Find(RawDocuments.OwnerFilter(owner))
            .Sort(new BsonDocument(MigrationCollections.IdElement, 1))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    private static async Task<BsonDocument?> HeadAsync(IMongoDatabase database, string collection, OwnerId owner, CancellationToken cancellationToken)
    {
        var heads = await FindAsync(database, collection, owner, cancellationToken).ConfigureAwait(false);

        // The unique index on ownerId allows one head per owner; two would be a broken database, not something to migrate.
        return heads.Count <= 1 ? heads.SingleOrDefault() : throw new InvalidOperationException($"{collection} holds more than one head for an owner.");
    }
}

/// <summary>Helpers for raw stored documents.</summary>
internal static class RawDocuments
{
    /// <summary>The filter on one owner; part of every read and write of the migration except the listing of owners (C23).</summary>
    public static BsonDocument OwnerFilter(OwnerId owner) => new(MigrationCollections.OwnerElement, Uuid(owner.Value));

    /// <summary>A UUID as stored (binary subtype 4).</summary>
    public static BsonBinaryData Uuid(Guid value) => new(value, GuidRepresentation.Standard);

    /// <summary>The GUID of a stored UUID, or <c>null</c> when <paramref name="value"/> is not one.</summary>
    public static Guid? AsGuid(BsonValue? value) =>
        value is BsonBinaryData { SubType: BsonBinarySubType.UuidStandard } binary ? binary.ToGuid() : null;

    /// <summary>The document's <c>_id</c> as a GUID; every migrated document has a UUID <c>_id</c>.</summary>
    public static Guid Id(BsonDocument document) =>
        AsGuid(document[MigrationCollections.IdElement]) ?? throw new InvalidOperationException("A document's _id is not a standard UUID.");

    /// <summary>Whether two documents have the same bytes (both absent counts as the same).</summary>
    public static bool SameBytes(BsonDocument? first, BsonDocument? second) =>
        first is null || second is null ? first is null && second is null : first.ToBson().AsSpan().SequenceEqual(second.ToBson());

    /// <summary>Whether two sets of documents hold the same documents by <c>_id</c>, each with the same bytes.</summary>
    public static bool SameDocuments(IReadOnlyCollection<BsonDocument> first, IReadOnlyCollection<BsonDocument> second)
    {
        if (first.Count != second.Count)
        {
            return false;
        }

        var byId = second.ToDictionary(document => document[MigrationCollections.IdElement]);
        return first.All(document => byId.TryGetValue(document[MigrationCollections.IdElement], out var other) && SameBytes(document, other));
    }

    /// <summary>Every standard UUID inside <paramref name="document"/>, at any depth, except its own <c>_id</c> and <c>ownerId</c>.</summary>
    public static IEnumerable<Guid> ReferencedIds(BsonDocument document) =>
        document.Elements
            .Where(element => element.Name is not (MigrationCollections.IdElement or MigrationCollections.OwnerElement))
            .SelectMany(element => UuidsIn(element.Value));

    private static IEnumerable<Guid> UuidsIn(BsonValue value) => value switch
    {
        BsonDocument nested => nested.Elements.SelectMany(element => UuidsIn(element.Value)),
        BsonArray array => array.SelectMany(UuidsIn),
        _ => AsGuid(value) is { } id ? [id] : [],
    };
}
