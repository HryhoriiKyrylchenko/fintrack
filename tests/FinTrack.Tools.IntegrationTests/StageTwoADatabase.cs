using System.Globalization;
using FinTrack.Budget.Application;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Settings;
using FinTrack.Budget.Infrastructure;
using FinTrack.Shared.Infrastructure.Ledger;
using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Infrastructure.Owners;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Persistence;
using FinTrack.Shared.Kernel.Time;
using FinTrack.Tests.Common;
using FinTrack.Tools.Migrate;
using FinTrack.Tools.Migrate.AccountsFromBudget;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FinTrack.Tools.IntegrationTests;

/// <summary>
/// One stage 2a database of its own for one test (the tool works on every owner of a database), dropped at the end. The server comes from
/// <c>FINTRACK_TEST_MONGO</c> (default: the local single-node replica set). Budget is composed as the Api composes it, so its own documents
/// (settings, a bucket, a deposit) and its ledger head are written by the real ledger; the stage 2a accounts, observations and reversals
/// are written by hand, element for element in the shapes step 3 pinned (now pinned in the Accounts tests, <c>MigrationPremiseTests</c>).
/// The clock is a <see cref="FakeClock"/> (2026-01-15 in Warsaw).
/// </summary>
internal sealed class StageTwoADatabase : IAsyncDisposable
{
    public static readonly DateOnly Today = new(2026, 1, 15);

    private const string DefaultConnectionString = "mongodb://localhost:27017/?replicaSet=rs0";

    private readonly ServiceProvider services;

    public StageTwoADatabase()
    {
        var connectionString = Environment.GetEnvironmentVariable("FINTRACK_TEST_MONGO") is { Length: > 0 } configured
            ? configured
            : DefaultConnectionString;
        Name = $"fintrack_it_tools_{DateTime.UtcNow:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}"[..48];

        services = new ServiceCollection()
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .AddSingleton<IClock>(Clock)
            .AddFinTrackMongo(options =>
            {
                options.ConnectionString = connectionString;
                options.DatabaseName = Name;
            })
            .AddMongoLedger()
            .AddBudget()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    public string Name { get; }

    public FakeClock Clock { get; } = new();

    public IMongoClient Client => services.GetRequiredService<IMongoClient>();

    public IMongoDatabase Database => services.GetRequiredService<IMongoDatabase>();

    public static OwnerId NewOwner() => OwnerId.From(Guid.NewGuid());

    public static BsonBinaryData Uuid(Guid value) => new(value, GuidRepresentation.Standard);

    public static BsonDocument OwnerFilter(OwnerId owner) => new("ownerId", Uuid(owner.Value));

    /// <summary>Budget's collections and indexes, as the Api creates them; the Accounts collections do not exist in stage 2a.</summary>
    public async Task InitializeAsync(CancellationToken cancellationToken) =>
        await services.GetRequiredService<MongoIndexRunner>().EnsureCreatedAsync(cancellationToken);

    public IMongoCollection<BsonDocument> Raw(string collection) => Database.GetCollection<BsonDocument>(collection);

    /// <summary>
    /// A stage 2a owner: Budget's settings, a savings bucket and a deposit (through the ledger); two accounts (one archived, in another
    /// currency); three observations, two of them in one group (as <c>RecordAccountBalances</c> wrote them) and one reversed.
    /// </summary>
    public async Task<SeededOwner> SeedOwnerAsync(CancellationToken cancellationToken)
    {
        var owner = NewOwner();
        var bucket = Bucket.Create(BucketId.From(Guid.CreateVersion7()), owner, "Cushion", Currency.Pln, BucketKind.Savings, null, []).Value;
        var settings = OwnerSettings.Create(Guid.CreateVersion7(), owner, Currency.Pln, "Europe/Warsaw", "pl-PL", RemainderPolicy.Ask).Value;
        var deposit = Deposit.Create(NewEntryId(), owner, bucket.BucketId, Money.From(500m, Currency.Pln), Today.AddDays(-20), Today, EntryInfo.None, Clock.UtcNow).Value;
        await CommitBudgetAsync(owner, [deposit], [settings, bucket], cancellationToken);

        var group = Guid.CreateVersion7();
        var main = await InsertAsync(MigrationCollections.BudgetAccounts, AccountDocument(owner, Guid.CreateVersion7(), "Main bank", "PLN", "Bank", "Active", version: 1), cancellationToken);
        var wallet = await InsertAsync(MigrationCollections.BudgetAccounts, AccountDocument(owner, Guid.CreateVersion7(), "Travel wallet", "EUR", "Cash", "Archived", version: 2), cancellationToken);

        var first = ObservationDocument(owner, Guid.CreateVersion7(), Id(main), 300.00m, "PLN", Today.AddDays(-10));
        first.InsertAt(first.IndexOfName("tags"), new BsonElement("note", "Statement"));
        first["tags"] = new BsonArray { "month end" };
        first.InsertAt(first.IndexOfName("source"), new BsonElement("groupId", Uuid(group)));
        var firstStored = await InsertAsync(BudgetCollections.Journal, first, cancellationToken);

        var inWallet = ObservationDocument(owner, Guid.CreateVersion7(), Id(wallet), 40.00m, "EUR", Today.AddDays(-10));
        inWallet.InsertAt(inWallet.IndexOfName("source"), new BsonElement("groupId", Uuid(group)));
        var inWalletStored = await InsertAsync(BudgetCollections.Journal, inWallet, cancellationToken);

        var reversed = await InsertAsync(BudgetCollections.Journal, ObservationDocument(owner, Guid.CreateVersion7(), Id(main), 200.00m, "PLN", Today.AddDays(-3)), cancellationToken);
        var reversal = await InsertAsync(BudgetCollections.Journal, ReversalDocument(owner, Guid.CreateVersion7(), Id(reversed), Today.AddDays(-1)), cancellationToken);

        return new SeededOwner(owner, group, bucket.BucketId, [main, wallet], [firstStored, inWalletStored, reversed], [reversal]);
    }

    /// <summary>Commits Budget documents through the real ledger, as a Budget command would.</summary>
    public async Task CommitBudgetAsync(OwnerId owner, IReadOnlyList<IAppendOnlyDocument> appends, IReadOnlyList<IMutableDocument> saves, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ScopedOwnerContext>().Set(owner);
        var ledger = scope.ServiceProvider.GetRequiredService<ILedger>();
        var version = await ledger.GetVersionAsync(BudgetLedger.Name, cancellationToken);
        (await ledger.CommitAsync(new LedgerCommit(BudgetLedger.Name, version, appends, saves), cancellationToken)).IsSuccess.ShouldBeTrue();
    }

    /// <summary>Inserts a raw document and returns it as the database holds it (the server puts <c>_id</c> first).</summary>
    public async Task<BsonDocument> InsertAsync(string collection, BsonDocument document, CancellationToken cancellationToken)
    {
        await Raw(collection).InsertOneAsync(document, cancellationToken: cancellationToken);
        return await Raw(collection).Find(new BsonDocument("_id", document["_id"])).SingleAsync(cancellationToken);
    }

    /// <summary>The owner's documents of one collection, ordered by <c>_id</c>.</summary>
    public async Task<List<BsonDocument>> FindAsync(string collection, OwnerId owner, CancellationToken cancellationToken) =>
        await Raw(collection).Find(OwnerFilter(owner)).Sort(new BsonDocument("_id", 1)).ToListAsync(cancellationToken);

    /// <summary>Every collection and every document of the database (indexes included), to show that nothing was written.</summary>
    public async Task<List<BsonDocument>> DumpAsync(CancellationToken cancellationToken) => await DumpAsync(new BsonDocument(), cancellationToken);

    /// <summary>Every document of <paramref name="owner"/> in every collection.</summary>
    public async Task<List<BsonDocument>> DumpOwnerAsync(OwnerId owner, CancellationToken cancellationToken) => await DumpAsync(OwnerFilter(owner), cancellationToken);

    /// <summary>The tool as <c>Program</c> composes it, with the test's clock and a backup check of the test's choice.</summary>
    public AccountsFromBudgetMigration Migration(
        TextWriter output,
        IBackupMarkerCheck? backupCheck = null,
        Func<OwnerId, CancellationToken, Task>? insideTransaction = null,
        Func<OwnerId, CancellationToken, Task>? beforeTransaction = null) =>
        new(Client, backupCheck ?? new AcceptingBackupCheck(), Clock, output, insideTransaction, beforeTransaction);

    /// <summary>Runs the tool on this database: a dry run, or an apply with a backup the given check accepts.</summary>
    public Task<int> RunAsync(
        bool apply,
        TextWriter output,
        CancellationToken cancellationToken,
        IBackupMarkerCheck? backupCheck = null,
        Func<OwnerId, CancellationToken, Task>? insideTransaction = null,
        Func<OwnerId, CancellationToken, Task>? beforeTransaction = null) =>
        Migration(output, backupCheck, insideTransaction, beforeTransaction).RunAsync(Arguments(apply), cancellationToken);

    public MigrateArguments Arguments(bool apply) => new(Name, "unused: the client is given", apply, apply ? "C:/backups/2026-01-15_0930" : null);

    // The stage 2a shapes, as Budget's raw-BSON tests pinned them (budget_accounts, and BalanceObserved and Reversal in budget_journal).
    public static BsonDocument AccountDocument(OwnerId owner, Guid id, string name, string currency, string kind, string status, long version) => new()
    {
        { "_id", Uuid(id) },
        { "ownerId", Uuid(owner.Value) },
        { "schemaVersion", 1 },
        { "version", version },
        { "createdAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        { "updatedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        { "name", name },
        { "currency", currency },
        { "kind", kind },
        { "status", status },
    };

    public static BsonDocument ObservationDocument(OwnerId owner, Guid id, Guid account, decimal balance, string currency, DateOnly occurredOn) => new()
    {
        { "_id", Uuid(id) },
        { "type", "BalanceObserved" },
        { "ownerId", Uuid(owner.Value) },
        { "schemaVersion", 1 },
        { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        { "occurredOn", occurredOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) },
        { "tags", new BsonArray() },
        { "source", "Manual" },
        { "accountId", Uuid(account) },
        { "balance", new BsonDocument { { "amount", new BsonDecimal128(balance) }, { "currency", currency } } },
    };

    public static BsonDocument ReversalDocument(OwnerId owner, Guid id, Guid reversed, DateOnly occurredOn) => new()
    {
        { "_id", Uuid(id) },
        { "type", "Reversal" },
        { "ownerId", Uuid(owner.Value) },
        { "schemaVersion", 1 },
        { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        { "occurredOn", occurredOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) },
        { "tags", new BsonArray() },
        { "source", "Manual" },
        { "reversedEntryId", Uuid(reversed) },
    };

    public static Guid Id(BsonDocument document) => document["_id"].AsBsonBinaryData.ToGuid(GuidRepresentation.Standard);

    public static JournalEntryId NewEntryId() => JournalEntryId.From(Guid.CreateVersion7());

    public async ValueTask DisposeAsync()
    {
        await Client.DropDatabaseAsync(Name);
        await services.DisposeAsync();
    }

    private async Task<List<BsonDocument>> DumpAsync(BsonDocument filter, CancellationToken cancellationToken)
    {
        using var cursor = await Database.ListCollectionNamesAsync(cancellationToken: cancellationToken);
        var names = (await cursor.ToListAsync(cancellationToken)).Order(StringComparer.Ordinal).ToList();

        var dump = new List<BsonDocument>();
        foreach (var name in names)
        {
            if (filter.ElementCount == 0)
            {
                using var indexes = await Raw(name).Indexes.ListAsync(cancellationToken);
                dump.Add(new BsonDocument { { "collection", name }, { "indexes", new BsonArray(await indexes.ToListAsync(cancellationToken)) } });
            }

            foreach (var document in await Raw(name).Find(filter).Sort(new BsonDocument("_id", 1)).ToListAsync(cancellationToken))
            {
                dump.Add(new BsonDocument { { "collection", name }, { "document", document } });
            }
        }

        return dump;
    }
}

/// <summary>What <see cref="StageTwoADatabase.SeedOwnerAsync"/> wrote for one owner.</summary>
/// <param name="Owner">The owner.</param>
/// <param name="Group">The group of the first two observations.</param>
/// <param name="BucketId">Budget's bucket.</param>
/// <param name="Accounts">The <c>budget_accounts</c> documents, as stored.</param>
/// <param name="Observations">The <c>BalanceObserved</c> entries, as stored.</param>
/// <param name="Reversals">The reversal of the third observation, as stored.</param>
internal sealed record SeededOwner(
    OwnerId Owner,
    Guid Group,
    BucketId BucketId,
    IReadOnlyList<BsonDocument> Accounts,
    IReadOnlyList<BsonDocument> Observations,
    IReadOnlyList<BsonDocument> Reversals)
{
    /// <summary>Everything that moves to <c>accounts_journal</c>, ordered by <c>_id</c>.</summary>
    public List<BsonDocument> Journal => [.. Observations.Concat(Reversals).OrderBy(StageTwoADatabase.Id)];
}

/// <summary>A backup check that accepts every backup and records what it was asked (the marker itself is slice 2 of step 18).</summary>
internal sealed class AcceptingBackupCheck : IBackupMarkerCheck
{
    public List<(string Folder, string Database, IReadOnlyList<LedgerHeadRecord> Heads)> Calls { get; } = [];

    public Task<BackupMarkerOutcome> CheckAsync(string backupFolder, string database, IReadOnlyList<LedgerHeadRecord> currentHeads, CancellationToken cancellationToken)
    {
        Calls.Add((backupFolder, database, currentHeads));
        return Task.FromResult(BackupMarkerOutcome.Accept());
    }
}
