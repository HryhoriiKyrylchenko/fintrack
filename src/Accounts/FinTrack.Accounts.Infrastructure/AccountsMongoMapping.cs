using System.Linq.Expressions;
using System.Reflection;
using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Shared.Infrastructure.Mongo;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Conventions;

namespace FinTrack.Accounts.Infrastructure;

/// <summary>
/// How the Accounts domain types are stored (ARCHITECTURE 2.2, 14.2, plan 2 C22). The shapes are the ones Budget stored accounts and
/// balances in until the move (<c>budget_accounts</c>, <c>budget_journal</c>), element for element and in the same order, so the one-time
/// migration (C23) copies documents verbatim; a raw-BSON test pins that a document written by Budget's mapping reads here and writes back
/// the same bytes.
/// </summary>
/// <remarks>
/// <para>The pattern of Budget's mapping:</para>
/// <list type="bullet">
/// <item><description>every stored property is mapped by hand with an explicit element name (no automatic mapping, no naming convention);</description></item>
/// <item><description>every element is required, except a field that is optional by design (<see cref="MapOptional"/>): not written when empty, read as empty when missing;</description></item>
/// <item><description>the type's private constructor restores a stored document; its parameters are matched to the mapped properties by name;</description></item>
/// <item><description>unknown elements make reading fail;</description></item>
/// <item><description>the journal's types share <c>accounts_journal</c>: the root <see cref="AccountsJournalEntry"/> maps the common fields,
/// each type its own, and the element <c>type</c> holds the stable name from <see cref="JournalEntryTypes"/>, never the CLR name.</description></item>
/// </list>
/// <para>
/// Class maps and discriminators belong to the CLR type for the whole process, so this mapping has its own root, apart from Budget's. Both
/// can live in one process: the driver resolves a <c>type</c> value among the types assignable to the collection's nominal type, so
/// <c>BalanceObserved</c> read as an <see cref="AccountsJournalEntry"/> is this context's type. Value formats (IDs, currencies, instants,
/// the entry source) come from <see cref="MongoSerialization"/>.
/// </para>
/// </remarks>
public static class AccountsMongoMapping
{
    /// <summary>The element that holds an entry's type name.</summary>
    public const string TypeElement = "type";

    private static readonly Lock Gate = new();
    private static bool registered;

    /// <summary>
    /// The stable stored name of each journal entry type (ARCHITECTURE 4.2, 14.2): the names Budget stored them under. Written out by hand:
    /// a stored name must never follow a renamed class. Every concrete entry type must be listed.
    /// </summary>
    public static IReadOnlyDictionary<Type, string> JournalEntryTypes { get; } = new Dictionary<Type, string>
    {
        [typeof(BalanceObserved)] = "BalanceObserved",
        [typeof(Reversal)] = "Reversal",
    };

    /// <summary>Registers the class maps. Safe to call more than once and from several threads.</summary>
    public static void Register()
    {
        lock (Gate)
        {
            if (registered)
            {
                return;
            }

            MongoSerialization.Register();
            BsonClassMap.RegisterClassMap<Account>(MapAccount);

            BsonSerializer.RegisterDiscriminatorConvention(typeof(AccountsJournalEntry), new ScalarDiscriminatorConvention(TypeElement));
            BsonClassMap.RegisterClassMap<AccountsJournalEntry>(MapJournalEntry);
            BsonClassMap.RegisterClassMap<BalanceObserved>(MapBalanceObserved);
            BsonClassMap.RegisterClassMap<Reversal>(MapReversal);

            registered = true;
        }
    }

    // The owner's accounts: every element is required (an account always has a name), except the purpose.
    private static void MapAccount(BsonClassMap<Account> map)
    {
        map.MapIdMember(account => account.Id);
        Map(map, account => account.OwnerId, "ownerId");
        Map(map, account => account.SchemaVersion, "schemaVersion");
        Map(map, account => account.Version, "version");
        Map(map, account => account.CreatedAt, "createdAt");
        Map(map, account => account.UpdatedAt, "updatedAt");
        Map(map, account => account.Name, "name");
        Map(map, account => account.Currency, "currency");
        Map(map, account => account.Kind, "kind");
        Map(map, account => account.Status, "status");

        // Optional by design (plan 2 C24): written only when Spending, and a missing element (an earlier or migrated account) reads as Savings.
        map.MapMember(account => account.Purpose).SetElementName("purpose").SetIsRequired(false)
            .SetDefaultValue(AccountPurpose.Savings).SetIgnoreIfDefault(true);
        map.SetIgnoreExtraElements(false);
        MapPrivateConstructor(map);
    }

    private static void MapJournalEntry(BsonClassMap<AccountsJournalEntry> map)
    {
        // The root of the journal's types: the "type" element is always written.
        map.SetIsRootClass(true);
        map.MapIdMember(entry => entry.Id);
        Map(map, entry => entry.OwnerId, "ownerId");
        Map(map, entry => entry.SchemaVersion, "schemaVersion");
        Map(map, entry => entry.RecordedAt, "recordedAt");
        Map(map, entry => entry.OccurredOn, "occurredOn");
        MapOptional(map, entry => entry.Note, "note");
        Map(map, entry => entry.Tags, "tags");
        MapOptional(map, entry => entry.GroupId, "groupId");
        Map(map, entry => entry.Source, "source");
        MapOptional(map, entry => entry.ExternalId, "externalId");
        map.SetIgnoreExtraElements(false);
    }

    private static void MapBalanceObserved(BsonClassMap<BalanceObserved> map)
    {
        Map(map, observed => observed.AccountId, "accountId");
        Map(map, observed => observed.Balance, "balance");
        MapEntryType(map);
    }

    private static void MapReversal(BsonClassMap<Reversal> map)
    {
        Map(map, reversal => reversal.ReversedEntryId, "reversedEntryId");
        MapEntryType(map);
    }

    // A concrete entry type: its stable name and its private constructor.
    private static void MapEntryType<TEntry>(BsonClassMap<TEntry> map)
        where TEntry : AccountsJournalEntry
    {
        map.SetDiscriminator(JournalEntryTypes[typeof(TEntry)]);
        map.SetIgnoreExtraElements(false);
        MapPrivateConstructor(map);
    }

    private static void Map<TDocument, TMember>(BsonClassMap<TDocument> map, Expression<Func<TDocument, TMember>> member, string elementName) =>
        map.MapMember(member).SetElementName(elementName).SetIsRequired(true);

    // A field that is optional by design: never written when empty (no "null" in the stored document), and a missing element reads as
    // empty. Only for fields the domain allows to be empty.
    private static void MapOptional<TDocument, TMember>(BsonClassMap<TDocument> map, Expression<Func<TDocument, TMember>> member, string elementName) =>
        map.MapMember(member).SetElementName(elementName).SetIsRequired(false).SetDefaultValue((object?)null).SetIgnoreIfNull(true);

    // The single private constructor, with its parameters matched to the type's properties by name (inherited properties count). A
    // parameter without a property is a bug; a property that is not mapped fails when the map is frozen.
    private static void MapPrivateConstructor<TDocument>(BsonClassMap<TDocument> map)
    {
        var constructor = typeof(TDocument).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var properties = typeof(TDocument).GetProperties(BindingFlags.Instance | BindingFlags.Public).Select(property => property.Name).ToList();

        var arguments = constructor.GetParameters()
            .Select(parameter => properties.SingleOrDefault(property => string.Equals(property, parameter.Name, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"{typeof(TDocument).Name}: constructor parameter '{parameter.Name}' has no property."))
            .ToArray();

        map.MapConstructor(constructor, arguments);
    }
}
