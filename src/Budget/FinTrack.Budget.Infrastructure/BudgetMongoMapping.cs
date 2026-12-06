using System.Linq.Expressions;
using System.Reflection;
using FinTrack.Budget.Domain.Accounts;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Settings;
using FinTrack.Shared.Infrastructure.Mongo;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Conventions;

namespace FinTrack.Budget.Infrastructure;

/// <summary>
/// How Budget's domain types are stored. The stored format is permanent (ARCHITECTURE 2.2), so
/// every type is mapped explicitly here; Domain has no database attributes.
/// </summary>
/// <remarks>
/// <para>The pattern, reused by every Budget document type:</para>
/// <list type="bullet">
/// <item><description>every stored property is mapped by hand with an explicit element name, so renaming a C# property never changes what is stored (no automatic mapping, no naming convention);</description></item>
/// <item><description>every element is required, except a field that is optional by design (<see cref="MapOptional"/>): it is not written when empty and reads as empty when missing, so adding such a field later needs no upcaster (ARCHITECTURE 4.1);</description></item>
/// <item><description>the type's private constructor restores a stored document; its parameters are matched to the mapped properties by name;</description></item>
/// <item><description>unknown elements make reading fail, as for every stored type;</description></item>
/// <item><description>journal entry types share <c>budget_journal</c>: the root <see cref="JournalEntry"/> maps the common
/// fields, each type its own, and the element <c>type</c> holds the stable name from <see cref="JournalEntryTypes"/>,
/// never the CLR name (plan 1a D1; a guard test requires a name for every entry type).</description></item>
/// </list>
/// <para>
/// Value formats (IDs, currencies, instants) come from the shared format in
/// <see cref="MongoSerialization"/>. Like that format, class maps are global to the process and
/// must be registered before the first use; <see cref="BudgetServiceCollectionExtensions.AddBudget"/> does it.
/// </para>
/// </remarks>
public static class BudgetMongoMapping
{
    /// <summary>The element that holds an entry's type name.</summary>
    public const string TypeElement = "type";

    private static readonly Lock Gate = new();
    private static bool registered;

    /// <summary>
    /// The stable stored name of each journal entry type (ARCHITECTURE 4.2). Written out by hand: a
    /// stored name must never follow a renamed class. Every concrete entry type must be listed.
    /// </summary>
    public static IReadOnlyDictionary<Type, string> JournalEntryTypes { get; } = new Dictionary<Type, string>
    {
        [typeof(OpeningBalance)] = "OpeningBalance",
        [typeof(Deposit)] = "Deposit",
        [typeof(Spend)] = "Spend",
        [typeof(Transfer)] = "Transfer",
        [typeof(Adjustment)] = "Adjustment",
        [typeof(Borrow)] = "Borrow",
        [typeof(Repayment)] = "Repayment",
        [typeof(PlanCreated)] = "PlanCreated",
        [typeof(PlanAmountChanged)] = "PlanAmountChanged",
        [typeof(PlanEndChanged)] = "PlanEndChanged",
        [typeof(PlanPaused)] = "PlanPaused",
        [typeof(PlanPauseChanged)] = "PlanPauseChanged",
        [typeof(ShortfallWaived)] = "ShortfallWaived",
        [typeof(LimitChanged)] = "LimitChanged",
        [typeof(RepaymentPlanChanged)] = "RepaymentPlanChanged",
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
            BsonClassMap.RegisterClassMap<OwnerSettings>(MapOwnerSettings);
            BsonClassMap.RegisterClassMap<Bucket>(MapBucket);
            BsonClassMap.RegisterClassMap<Account>(MapAccount);

            BsonSerializer.RegisterSerializer(new EntrySourceSerializer());
            BsonSerializer.RegisterDiscriminatorConvention(typeof(JournalEntry), new ScalarDiscriminatorConvention(TypeElement));
            BsonClassMap.RegisterClassMap<JournalEntry>(MapJournalEntry);
            BsonClassMap.RegisterClassMap<SingleBucketEntry>(MapSingleBucketEntry);
            BsonClassMap.RegisterClassMap<OpeningBalance>(MapEntryType);
            BsonClassMap.RegisterClassMap<Deposit>(MapDeposit);
            BsonClassMap.RegisterClassMap<Spend>(MapEntryType);
            BsonClassMap.RegisterClassMap<Adjustment>(MapAdjustment);
            BsonClassMap.RegisterClassMap<Transfer>(MapTransfer);
            BsonClassMap.RegisterClassMap<Borrow>(MapBorrow);
            BsonClassMap.RegisterClassMap<Repayment>(MapRepayment);
            BsonClassMap.RegisterClassMap<PlanCreated>(MapPlanCreated);
            BsonClassMap.RegisterClassMap<PlanAmountChanged>(MapPlanAmountChanged);
            BsonClassMap.RegisterClassMap<PlanEndChanged>(MapPlanEndChanged);
            BsonClassMap.RegisterClassMap<PlanPaused>(MapPlanPaused);
            BsonClassMap.RegisterClassMap<PlanPauseChanged>(MapPlanPauseChanged);
            BsonClassMap.RegisterClassMap<ShortfallWaived>(MapShortfallWaived);
            BsonClassMap.RegisterClassMap<LimitChanged>(MapLimitChanged);
            BsonClassMap.RegisterClassMap<RepaymentPlanChanged>(MapRepaymentPlanChanged);
            BsonClassMap.RegisterClassMap<BalanceObserved>(MapBalanceObserved);
            BsonClassMap.RegisterClassMap<Reversal>(MapReversal);

            registered = true;
        }
    }

    private static void MapOwnerSettings(BsonClassMap<OwnerSettings> map)
    {
        map.MapIdMember(settings => settings.Id);
        Map(map, settings => settings.OwnerId, "ownerId");
        Map(map, settings => settings.SchemaVersion, "schemaVersion");
        Map(map, settings => settings.Version, "version");
        Map(map, settings => settings.CreatedAt, "createdAt");
        Map(map, settings => settings.UpdatedAt, "updatedAt");
        Map(map, settings => settings.ReportingCurrency, "reportingCurrency");
        Map(map, settings => settings.TimeZone, "timeZone");
        Map(map, settings => settings.Locale, "locale");
        map.SetIgnoreExtraElements(false);
        MapPrivateConstructor(map);
    }

    private static void MapBucket(BsonClassMap<Bucket> map)
    {
        map.MapIdMember(bucket => bucket.Id);
        Map(map, bucket => bucket.OwnerId, "ownerId");
        Map(map, bucket => bucket.SchemaVersion, "schemaVersion");
        Map(map, bucket => bucket.Version, "version");
        Map(map, bucket => bucket.CreatedAt, "createdAt");
        Map(map, bucket => bucket.UpdatedAt, "updatedAt");
        MapOptional(map, bucket => bucket.Name, "name");
        Map(map, bucket => bucket.Currency, "currency");
        Map(map, bucket => bucket.Kind, "kind");
        MapOptional(map, bucket => bucket.Profile, "profile");
        Map(map, bucket => bucket.Status, "status");
        Map(map, bucket => bucket.SystemRole, "systemRole");
        map.SetIgnoreExtraElements(false);
        MapPrivateConstructor(map);
    }

    // The owner's accounts (plan 2 C2): like a bucket, but every element is required (an account always has a name).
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
        map.SetIgnoreExtraElements(false);
        MapPrivateConstructor(map);
    }

    private static void MapJournalEntry(BsonClassMap<JournalEntry> map)
    {
        // The root of the journal's types: the "type" element is always written, also for a single type.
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

    // The fields of every single-bucket entry, stored after the common ones (the Deposit shape of step 6).
    private static void MapSingleBucketEntry(BsonClassMap<SingleBucketEntry> map)
    {
        Map(map, entry => entry.BucketId, "bucketId");
        Map(map, entry => entry.Amount, "amount");
        map.SetIgnoreExtraElements(false);
    }

    private static void MapTransfer(BsonClassMap<Transfer> map)
    {
        Map(map, transfer => transfer.FromBucketId, "fromBucketId");
        Map(map, transfer => transfer.ToBucketId, "toBucketId");
        Map(map, transfer => transfer.FromAmount, "fromAmount");
        Map(map, transfer => transfer.ToAmount, "toAmount");
        MapOptional(map, transfer => transfer.Fee, "fee");
        Map(map, transfer => transfer.Rate, "rate");
        MapOptional(map, transfer => transfer.PlanId, "planId");
        MapEntryType(map);
    }

    // The single-bucket fields, then the plan only for a contribution to one (plan 1b B9): a 1a deposit reads unchanged.
    private static void MapDeposit(BsonClassMap<Deposit> map)
    {
        MapOptional(map, deposit => deposit.PlanId, "planId");
        MapEntryType(map);
    }

    // The bucket, the monthly amount, the first month, and the last month only when the plan has an end (plan 1b B7).
    private static void MapPlanCreated(BsonClassMap<PlanCreated> map)
    {
        Map(map, created => created.BucketId, "bucketId");
        Map(map, created => created.Amount, "amount");
        Map(map, created => created.ValidFrom, "validFrom");
        MapOptional(map, created => created.ValidTo, "validTo");
        MapEntryType(map);
    }

    private static void MapPlanAmountChanged(BsonClassMap<PlanAmountChanged> map)
    {
        Map(map, changed => changed.PlanId, "planId");
        Map(map, changed => changed.Amount, "amount");
        Map(map, changed => changed.From, "from");
        MapEntryType(map);
    }

    // The plan, and the last month only when the plan keeps an end (absent: the end is removed).
    private static void MapPlanEndChanged(BsonClassMap<PlanEndChanged> map)
    {
        Map(map, ended => ended.PlanId, "planId");
        MapOptional(map, ended => ended.ValidTo, "validTo");
        MapEntryType(map);
    }

    // The plan, the first month, the last month only when the pause has one (plan 1b B10), and the mode by name.
    private static void MapPlanPaused(BsonClassMap<PlanPaused> map)
    {
        Map(map, paused => paused.PlanId, "planId");
        Map(map, paused => paused.From, "from");
        MapOptional(map, paused => paused.To, "to");
        Map(map, paused => paused.Mode, "mode");
        MapEntryType(map);
    }

    private static void MapPlanPauseChanged(BsonClassMap<PlanPauseChanged> map)
    {
        Map(map, changed => changed.PauseId, "pauseId");
        Map(map, changed => changed.From, "from");
        MapOptional(map, changed => changed.To, "to");
        Map(map, changed => changed.Mode, "mode");
        MapEntryType(map);
    }

    // The plan and the amount; the reason is the common note, always written for this type (plan 1b B11).
    private static void MapShortfallWaived(BsonClassMap<ShortfallWaived> map)
    {
        Map(map, waived => waived.PlanId, "planId");
        Map(map, waived => waived.Amount, "amount");
        MapEntryType(map);
    }

    // The bucket, and the limit only when the change sets one (absent: the limit is removed, plan 1b B12).
    private static void MapLimitChanged(BsonClassMap<LimitChanged> map)
    {
        Map(map, changed => changed.BucketId, "bucketId");
        MapOptional(map, changed => changed.Limit, "limit");
        MapEntryType(map);
    }

    // The lender, the principal, and the destination only when the money stayed in the app (plan 1b B2).
    private static void MapBorrow(BsonClassMap<Borrow> map)
    {
        Map(map, borrow => borrow.LenderBucketId, "lenderBucketId");
        Map(map, borrow => borrow.Principal, "principal");
        MapOptional(map, borrow => borrow.ToBucketId, "toBucketId");
        MapEntryType(map);
    }

    // The loan, the amount, and the source only when the money came from a bucket (plan 1b B2).
    private static void MapRepayment(BsonClassMap<Repayment> map)
    {
        Map(map, repayment => repayment.LoanId, "loanId");
        Map(map, repayment => repayment.Amount, "amount");
        MapOptional(map, repayment => repayment.FromBucketId, "fromBucketId");
        MapEntryType(map);
    }

    // The loan, the monthly amount and its first month (plan 1b B13).
    private static void MapRepaymentPlanChanged(BsonClassMap<RepaymentPlanChanged> map)
    {
        Map(map, changed => changed.LoanId, "loanId");
        Map(map, changed => changed.Amount, "amount");
        Map(map, changed => changed.From, "from");
        MapEntryType(map);
    }

    // The single-bucket fields, then the direction by name (plan 1b B14).
    private static void MapAdjustment(BsonClassMap<Adjustment> map)
    {
        Map(map, adjustment => adjustment.Direction, "direction");
        MapEntryType(map);
    }

    // The account and its balance on the entry's day (plan 2 C3); moves no money and names no bucket.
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
        where TEntry : JournalEntry
    {
        map.SetDiscriminator(JournalEntryTypes[typeof(TEntry)]);
        map.SetIgnoreExtraElements(false);
        MapPrivateConstructor(map);
    }

    private static void Map<TDocument, TMember>(BsonClassMap<TDocument> map, Expression<Func<TDocument, TMember>> member, string elementName) =>
        map.MapMember(member).SetElementName(elementName).SetIsRequired(true);

    // A field that is optional by design: never written when empty (no "null" in the stored document),
    // and a missing element reads as empty. Only for fields the domain allows to be empty.
    private static void MapOptional<TDocument, TMember>(BsonClassMap<TDocument> map, Expression<Func<TDocument, TMember>> member, string elementName) =>
        map.MapMember(member).SetElementName(elementName).SetIsRequired(false).SetDefaultValue((object?)null).SetIgnoreIfNull(true);

    // The single private constructor, with its parameters matched to the type's properties by name
    // (constructor "timeZone" is property "TimeZone"; inherited properties count). A parameter without a
    // property is a bug; a property that is not mapped fails when the map is frozen.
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
