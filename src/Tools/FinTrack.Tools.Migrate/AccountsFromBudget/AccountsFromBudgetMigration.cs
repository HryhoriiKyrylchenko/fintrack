using FinTrack.Accounts.Application;
using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Accounts.Infrastructure;
using FinTrack.Budget.Application;
using FinTrack.Budget.Domain.Buckets;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Domain.Settings;
using FinTrack.Budget.Infrastructure;
using FinTrack.Shared.Infrastructure.Ledger;
using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Persistence;
using FinTrack.Shared.Kernel.Time;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FinTrack.Tools.Migrate.AccountsFromBudget;

/// <summary>What happened to one owner.</summary>
internal enum OwnerOutcome
{
    /// <summary>Nothing to move; nothing written.</summary>
    NothingToMove,

    /// <summary>Dry run: every check passed; nothing written.</summary>
    Ready,

    /// <summary>A check failed before any write, or Budget's ledger changed after the read (the transaction was aborted); nothing written for the owner.</summary>
    Refused,

    /// <summary>Moved in one transaction, and every proof check passed.</summary>
    Migrated,

    /// <summary>The transaction failed (nothing written), or a proof check failed after it.</summary>
    Failed,
}

/// <summary>
/// The verb <c>accounts-from-budget</c> (plan 2 C23): moves each owner's stage 2a accounts, balance observations and their reversals from
/// Budget's collections to the Accounts context's, verbatim, in one transaction per owner, and proves the move by replay.
/// </summary>
/// <remarks>
/// <para>Per owner (owners are listed across all owners, the one read outside an owner's ID, C23):</para>
/// <list type="number">
/// <item><description>read the owner's documents as raw BSON between two reads of both heads;</description></item>
/// <item><description>check closure (<see cref="ClosureChecks"/>); a dry run stops here and writes nothing;</description></item>
/// <item><description>with <c>--apply</c>, one transaction: the inserts into <c>accounts_*</c>, the deletes from <c>budget_*</c>, Budget's
/// head raised by one (checked for the version read) and the Accounts head created at version 1;</description></item>
/// <item><description>the proof of C23 (1), comparing before and after.</description></item>
/// </list>
/// <para>The output names owners and counts, never amounts, names or account IDs (2.7).</para>
/// </remarks>
internal sealed class AccountsFromBudgetMigration
{
    private static readonly TransactionOptions Transaction = new(
        readConcern: ReadConcern.Snapshot,
        readPreference: ReadPreference.Primary,
        writeConcern: WriteConcern.WMajority);

    private readonly IMongoClient client;
    private readonly IBackupMarkerCheck backupCheck;
    private readonly IClock clock;
    private readonly TextWriter output;
    private readonly Func<OwnerId, CancellationToken, Task>? insideTransaction;
    private readonly Func<OwnerId, CancellationToken, Task>? beforeTransaction;

    /// <summary>Creates the migration.</summary>
    /// <param name="client">The MongoDB client.</param>
    /// <param name="backupCheck">Checks <c>--backup</c> (<see cref="BackupMarkerCheck"/>).</param>
    /// <param name="clock">"Now": the instants written on the heads, and today for Budget's state.</param>
    /// <param name="output">Where the report goes.</param>
    /// <param name="insideTransaction">A test seam: runs inside each owner's transaction after every write, before the commit.</param>
    /// <param name="beforeTransaction">A test seam: runs for each owner on apply after its documents are read and checked, before its
    /// transaction starts (where a concurrent write by the app would land).</param>
    public AccountsFromBudgetMigration(
        IMongoClient client,
        IBackupMarkerCheck backupCheck,
        IClock clock,
        TextWriter output,
        Func<OwnerId, CancellationToken, Task>? insideTransaction = null,
        Func<OwnerId, CancellationToken, Task>? beforeTransaction = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(backupCheck);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(output);

        this.client = client;
        this.backupCheck = backupCheck;
        this.clock = clock;
        this.output = output;
        this.insideTransaction = insideTransaction;
        this.beforeTransaction = beforeTransaction;
    }

    /// <summary>Runs the migration; returns the exit code: 0 when every check passed or there was nothing to do, 1 otherwise.</summary>
    public async Task<int> RunAsync(MigrateArguments arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        BudgetMongoMapping.Register();
        AccountsMongoMapping.Register();

        output.WriteLine($"accounts-from-budget, database '{arguments.Database}', {(arguments.Apply ? "apply" : "dry run (nothing is written)")}");

        if (!await DatabaseExistsAsync(arguments.Database, cancellationToken).ConfigureAwait(false))
        {
            output.WriteLine($"The database '{arguments.Database}' does not exist on this server. Nothing done.");
            return 1;
        }

        var database = client.GetDatabase(arguments.Database);

        // The heads the accepted backup recorded (equal to the heads read here); each owner's commit must start from them.
        IReadOnlyList<LedgerHeadRecord>? backupHeads = null;
        if (arguments.BackupFolder is { } backupFolder)
        {
            var heads = await ReadAllHeadsAsync(database, cancellationToken).ConfigureAwait(false);
            var backup = await backupCheck.CheckAsync(backupFolder, arguments.Database, heads, cancellationToken).ConfigureAwait(false);
            if (!backup.Accepted)
            {
                output.WriteLine($"Backup refused: {backup.Reason} Nothing done.");
                return 1;
            }

            output.WriteLine("Backup accepted: its marker names this database and its ledger heads equal the current ones.");
            backupHeads = heads;
        }

        var owners = await ListOwnersAsync(database, cancellationToken).ConfigureAwait(false);
        if (owners.Count == 0)
        {
            output.WriteLine("Nothing to move: no owner has accounts or balance observations in Budget.");
            return 0;
        }

        if (arguments.Apply)
        {
            // Every ledger collection and the ledger indexes (one head per owner) exist before the first transaction.
            await new LedgerIndexInitializer(MigrationCollections.Ledgers()).CreateIndexesAsync(database, cancellationToken).ConfigureAwait(false);
        }

        var outcomes = new List<OwnerOutcome>();
        foreach (var owner in owners)
        {
            outcomes.Add(await MigrateOwnerAsync(database, owner, arguments.Apply, backupHeads, cancellationToken).ConfigureAwait(false));
        }

        output.WriteLine($"Summary: {owners.Count} owner(s); " + string.Join(", ", Enum.GetValues<OwnerOutcome>()
            .Select(outcome => $"{Describe(outcome)} {outcomes.Count(found => found == outcome)}")) + ".");

        return outcomes.All(outcome => outcome is OwnerOutcome.NothingToMove or OwnerOutcome.Ready or OwnerOutcome.Migrated) ? 0 : 1;
    }

    /// <summary>
    /// The owners to migrate: those with a document in <c>budget_accounts</c> or a <c>BalanceObserved</c> in <c>budget_journal</c>. This
    /// listing is the one read across all owners (C23, the third exception to owner scoping); everything after it is per owner.
    /// </summary>
    internal static async Task<IReadOnlyList<OwnerId>> ListOwnersAsync(IMongoDatabase database, CancellationToken cancellationToken)
    {
        var withAccounts = await database.GetCollection<BsonDocument>(MigrationCollections.BudgetAccounts)
            .DistinctAsync<BsonValue>(MigrationCollections.OwnerElement, FilterDefinition<BsonDocument>.Empty, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var withObservations = await database.GetCollection<BsonDocument>(BudgetCollections.Journal)
            .DistinctAsync<BsonValue>(
                MigrationCollections.OwnerElement,
                new BsonDocument(MigrationCollections.TypeElement, MigrationCollections.ObservationType),
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        var values = (await withAccounts.ToListAsync(cancellationToken).ConfigureAwait(false))
            .Concat(await withObservations.ToListAsync(cancellationToken).ConfigureAwait(false));

        return [.. values
            .Select(value => RawDocuments.AsGuid(value) ?? throw new InvalidOperationException("A stored ownerId is not a standard UUID."))
            .Distinct()
            .Order()
            .Select(OwnerId.From)];
    }

    /// <summary>Every document of every <c>*_ledger_heads</c> collection (all owners), for the backup check.</summary>
    internal static async Task<IReadOnlyList<LedgerHeadRecord>> ReadAllHeadsAsync(IMongoDatabase database, CancellationToken cancellationToken)
    {
        using var names = await database.ListCollectionNamesAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var headCollections = (await names.ToListAsync(cancellationToken).ConfigureAwait(false))
            .Where(name => name.EndsWith("_ledger_heads", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);

        var heads = new List<LedgerHeadRecord>();
        foreach (var collection in headCollections)
        {
            var documents = await database.GetCollection<BsonDocument>(collection).Find(FilterDefinition<BsonDocument>.Empty)
                .Sort(new BsonDocument(MigrationCollections.IdElement, 1)).ToListAsync(cancellationToken).ConfigureAwait(false);
            heads.AddRange(documents.Select(head => new LedgerHeadRecord(collection, RawDocuments.Id(head), head[MigrationCollections.VersionElement].ToInt64())));
        }

        return heads;
    }

    private static string Describe(OwnerOutcome outcome) => outcome switch
    {
        OwnerOutcome.NothingToMove => "nothing to move",
        OwnerOutcome.Ready => "ready",
        OwnerOutcome.Refused => "refused",
        OwnerOutcome.Migrated => "migrated",
        _ => "failed",
    };

    private async Task<bool> DatabaseExistsAsync(string name, CancellationToken cancellationToken)
    {
        using var names = await client.ListDatabaseNamesAsync(cancellationToken).ConfigureAwait(false);
        return (await names.ToListAsync(cancellationToken).ConfigureAwait(false)).Contains(name, StringComparer.Ordinal);
    }

    // Whether the owner's heads as read are the ones the accepted backup recorded: Budget's head always, the Accounts head when one exists.
    private static bool MatchesBackup(OwnerDocuments documents, IReadOnlyList<LedgerHeadRecord> backupHeads)
    {
        static bool Recorded(IReadOnlyList<LedgerHeadRecord> heads, string collection, BsonDocument head) =>
            heads.Contains(new LedgerHeadRecord(collection, RawDocuments.Id(head), head[MigrationCollections.VersionElement].ToInt64()));

        return documents.BudgetHead is { } budgetHead
            && Recorded(backupHeads, MigrationCollections.BudgetHeads, budgetHead)
            && (documents.AccountsHead is not { } accountsHead || Recorded(backupHeads, MigrationCollections.AccountsHeads, accountsHead));
    }

    private async Task<OwnerOutcome> MigrateOwnerAsync(
        IMongoDatabase database,
        OwnerId owner,
        bool apply,
        IReadOnlyList<LedgerHeadRecord>? backupHeads,
        CancellationToken cancellationToken)
    {
        output.WriteLine($"Owner {owner}:");

        OwnerDocuments? documents;
        MoveSet set;
        try
        {
            documents = await OwnerDocuments.ReadAsync(database, owner, cancellationToken).ConfigureAwait(false);
            if (documents is null)
            {
                output.WriteLine("  refused: a ledger head kept changing while reading; stop the app and run again. Nothing written.");
                return OwnerOutcome.Refused;
            }

            // Reading each head's version here too: a stored document of an unexpected shape refuses this owner, not the whole run.
            _ = documents.BudgetVersion;
            _ = documents.AccountsHead?[MigrationCollections.VersionElement].ToInt64();
            set = MoveSet.From(documents);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or MongoException or TimeoutException))
        {
            // Only the type name: a message could quote stored content (2.7).
            output.WriteLine($"  refused: a stored document of this owner is not in the expected shape ({exception.GetType().Name}); nothing written for this owner.");
            return OwnerOutcome.Refused;
        }

        output.WriteLine($"  to move: {set.Counts}");
        if (set.IsEmpty)
        {
            output.WriteLine("  nothing to move.");
            return OwnerOutcome.NothingToMove;
        }

        var closure = ClosureChecks.Run(documents, set);
        Print(closure.Checks);
        if (!closure.Passed || closure.Budget is not { } budget || closure.Source is not { } source)
        {
            output.WriteLine("  refused: nothing written for this owner.");
            return OwnerOutcome.Refused;
        }

        // What the proof compares with: Budget's state for today and every account's balances, from the documents as read.
        var today = budget.Settings?.Today(clock.UtcNow) ?? DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        IReadOnlyList<string> budgetBefore = [];
        IReadOnlyList<string> balancesBefore = [];
        var replays = ClosureChecks.Check("Budget's state and the accounts' balances replay from the documents as read", () =>
        {
            budgetBefore = StateFingerprints.OfBudget(budget, today);
            balancesBefore = StateFingerprints.OfAccounts(source);
        });
        Print([replays]);
        if (!replays.Passed)
        {
            output.WriteLine("  refused: nothing written for this owner.");
            return OwnerOutcome.Refused;
        }

        if (!apply)
        {
            output.WriteLine("  dry run: nothing written.");
            return OwnerOutcome.Ready;
        }

        // The backup must be of exactly the state this owner's commit starts from (C23); an apply always has an accepted backup.
        if (backupHeads is null || !MatchesBackup(documents, backupHeads))
        {
            output.WriteLine("  refused: Budget's ledger was written after the backup; stop the app, back up again and run again. Nothing written for this owner.");
            return OwnerOutcome.Refused;
        }

        if (beforeTransaction is not null)
        {
            await beforeTransaction(owner, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await CommitAsync(database, documents, set, closure.Target, cancellationToken).ConfigureAwait(false);
        }
        catch (LedgerChangedException)
        {
            output.WriteLine("  refused: Budget's ledger changed while the tool ran; stop the app and run again. The transaction was aborted, nothing written for this owner.");
            return OwnerOutcome.Refused;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            output.WriteLine($"  failed inside the transaction ({exception.GetType().Name}); it was aborted, nothing written for this owner.");
            return OwnerOutcome.Failed;
        }

        output.WriteLine($"  moved in one transaction: {set.Counts}.");

        var proof = await ProveAsync(database, documents, set, closure.Target, today, budgetBefore, balancesBefore, cancellationToken).ConfigureAwait(false);
        Print(proof);
        if (proof.All(check => check.Passed))
        {
            output.WriteLine("  proof passed.");
            return OwnerOutcome.Migrated;
        }

        output.WriteLine("  PROOF FAILED: the documents were moved, but a check above failed. Restore the backup before using the app.");
        return OwnerOutcome.Failed;
    }

    // One transaction for the owner (C23): the inserts, the deletes, Budget's head + 1 against the version read, the Accounts head at 1.
    private async Task CommitAsync(IMongoDatabase database, OwnerDocuments documents, MoveSet set, TargetState target, CancellationToken cancellationToken)
    {
        var owner = documents.Owner;
        var expectedVersion = documents.BudgetVersion;

        using var session = await client.StartSessionAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await session.WithTransactionAsync(
            async (transaction, token) =>
            {
                var now = new BsonDateTime(clock.UtcNow.UtcDateTime);

                if (target == TargetState.Empty)
                {
                    await InsertAsync(database, AccountsCollections.Accounts, set.Accounts, transaction, token).ConfigureAwait(false);
                    await InsertAsync(database, AccountsCollections.Journal, set.Journal, transaction, token).ConfigureAwait(false);
                }

                if (documents.AccountsHead is null)
                {
                    await database.GetCollection<BsonDocument>(MigrationCollections.AccountsHeads)
                        .InsertOneAsync(transaction, NewHead(owner, now), cancellationToken: token).ConfigureAwait(false);
                }

                await DeleteAsync(database, MigrationCollections.BudgetAccounts, owner, set.Accounts, transaction, token).ConfigureAwait(false);
                await DeleteAsync(database, BudgetCollections.Journal, owner, set.Journal, transaction, token).ConfigureAwait(false);

                var headFilter = new BsonDocument
                {
                    { MigrationCollections.IdElement, documents.BudgetHead![MigrationCollections.IdElement] },
                    { MigrationCollections.OwnerElement, RawDocuments.Uuid(owner.Value) },
                    { MigrationCollections.VersionElement, expectedVersion },
                };
                var raise = new BsonDocument("$set", new BsonDocument
                {
                    { MigrationCollections.VersionElement, new BsonInt64(expectedVersion + 1) },
                    { MigrationCollections.UpdatedAtElement, now },
                });
                var raised = await database.GetCollection<BsonDocument>(MigrationCollections.BudgetHeads)
                    .UpdateOneAsync(transaction, headFilter, raise, cancellationToken: token).ConfigureAwait(false);
                if (raised.ModifiedCount != 1)
                {
                    throw new LedgerChangedException("Budget's ledger head is no longer at the version read; the app must be stopped.");
                }

                if (insideTransaction is not null)
                {
                    await insideTransaction(owner, token).ConfigureAwait(false);
                }

                return true;
            },
            Transaction,
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task InsertAsync(IMongoDatabase database, string collection, IReadOnlyList<BsonDocument> documents, IClientSessionHandle transaction, CancellationToken cancellationToken)
    {
        if (documents.Count > 0)
        {
            // Copies: the driver must never touch the documents the proof compares with.
            await database.GetCollection<BsonDocument>(collection)
                .InsertManyAsync(transaction, documents.Select(document => document.DeepClone().AsBsonDocument), cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static async Task DeleteAsync(IMongoDatabase database, string collection, OwnerId owner, IReadOnlyList<BsonDocument> documents, IClientSessionHandle transaction, CancellationToken cancellationToken)
    {
        if (documents.Count == 0)
        {
            return;
        }

        var filter = new BsonDocument
        {
            { MigrationCollections.OwnerElement, RawDocuments.Uuid(owner.Value) },
            { MigrationCollections.IdElement, new BsonDocument("$in", new BsonArray(documents.Select(document => document[MigrationCollections.IdElement]))) },
        };
        var deleted = await database.GetCollection<BsonDocument>(collection).DeleteManyAsync(transaction, filter, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (deleted.DeletedCount != documents.Count)
        {
            throw new LedgerChangedException($"{collection} changed after it was read; the app must be stopped.");
        }
    }

    // The Accounts head, in the shape MongoLedger writes a LedgerHead (server-generated UUIDv7, version 1), read back in the proof.
    private BsonDocument NewHead(OwnerId owner, BsonDateTime now) => new()
    {
        { MigrationCollections.IdElement, RawDocuments.Uuid(Guid.CreateVersion7(clock.UtcNow)) },
        { MigrationCollections.OwnerElement, RawDocuments.Uuid(owner.Value) },
        { "schemaVersion", 1 },
        { MigrationCollections.VersionElement, 1L },
        { "createdAt", now },
        { MigrationCollections.UpdatedAtElement, now },
    };

    // The proof of C23 (1), each check on its own so one failure does not hide the others.
    private async Task<IReadOnlyList<CheckOutcome>> ProveAsync(
        IMongoDatabase database,
        OwnerDocuments before,
        MoveSet set,
        TargetState target,
        DateOnly today,
        IReadOnlyList<string> budgetBefore,
        IReadOnlyList<string> balancesBefore,
        CancellationToken cancellationToken)
    {
        var owner = before.Owner;
        var after = await OwnerDocuments.ReadAsync(database, owner, cancellationToken).ConfigureAwait(false);
        if (after is null)
        {
            return [new CheckOutcome("the documents read again after the commit", false, "a ledger head kept changing")];
        }

        var checks = new List<CheckOutcome>
        {
            new("the remaining Budget documents are byte-identical",
                RawDocuments.SameDocuments(after.Settings, before.Settings)
                && RawDocuments.SameDocuments(after.Buckets, before.Buckets)
                && RawDocuments.SameDocuments(after.BudgetJournal, set.RemainingJournal)
                && after.BudgetAccounts.Count == 0),
            new("the moved documents are in the Accounts collections, byte-identical and nothing else",
                RawDocuments.SameDocuments(after.TargetAccounts, set.Accounts) && RawDocuments.SameDocuments(after.TargetJournal, set.Journal)),
        };

        var ownerContext = new FixedOwnerContext(owner);
        var ledger = new MongoLedger(client, database, ownerContext, clock, MigrationCollections.Ledgers());
        var budgetVersion = await ledger.GetVersionAsync(BudgetLedger.Name, cancellationToken).ConfigureAwait(false);
        var accountsVersion = await ledger.GetVersionAsync(AccountsLedger.Name, cancellationToken).ConfigureAwait(false);
        var expectedAccountsVersion = before.AccountsHead?[MigrationCollections.VersionElement].ToInt64() ?? 1;
        checks.Add(new CheckOutcome(
            target == TargetState.Empty ? "Budget's ledger version is raised by one, the Accounts ledger version is 1" : "Budget's ledger version is raised by one, the Accounts ledger version is unchanged",
            budgetVersion == before.BudgetVersion + 1 && accountsVersion == expectedAccountsVersion));

        BudgetDocuments? budgetAfter = null;
        AccountsDocuments? accountsAfter = null;
        var strict = await StrictReadAsync(database, ownerContext, cancellationToken).ConfigureAwait(false);
        if (strict.Error is null)
        {
            (budgetAfter, accountsAfter) = (strict.Budget, strict.Accounts);
        }

        checks.Add(new CheckOutcome("every moved and remaining document passes strict reading", strict.Error is null, strict.Error));
        checks.Add(ClosureChecks.Equal("Budget's state for today is equal before and after", () =>
            budgetAfter is not null && StateFingerprints.OfBudget(budgetAfter, today).SequenceEqual(budgetBefore, StringComparer.Ordinal)));
        checks.Add(ClosureChecks.Equal("every account's balance on every observed day, and its latest, is equal in the source and the target", () =>
            accountsAfter is not null && StateFingerprints.OfAccounts(accountsAfter).SequenceEqual(balancesBefore, StringComparer.Ordinal)));

        var again = await OwnerDocuments.ReadAsync(database, owner, cancellationToken).ConfigureAwait(false);
        var listed = await ListOwnersAsync(database, cancellationToken).ConfigureAwait(false);
        checks.Add(new CheckOutcome("a second run finds nothing to move for this owner", again is not null && MoveSet.From(again).IsEmpty && !listed.Contains(owner)));

        return checks;
    }

    // The owner's documents read as the contexts read them: through the owner-scoped collections, with each context's strict mapping.
    private async Task<(BudgetDocuments? Budget, AccountsDocuments? Accounts, string? Error)> StrictReadAsync(
        IMongoDatabase database,
        IOwnerContext ownerContext,
        CancellationToken cancellationToken)
    {
        try
        {
            var settings = await new MutableCollection<OwnerSettings>(database, BudgetCollections.Settings, ownerContext, clock)
                .FindAsync(FilterDefinition<OwnerSettings>.Empty, cancellationToken: cancellationToken).ConfigureAwait(false);
            var buckets = await new MutableCollection<Bucket>(database, BudgetCollections.Buckets, ownerContext, clock)
                .FindAsync(FilterDefinition<Bucket>.Empty, cancellationToken: cancellationToken).ConfigureAwait(false);
            var journal = await new AppendOnlyCollection<JournalEntry>(database, BudgetCollections.Journal, ownerContext)
                .FindAsync(FilterDefinition<JournalEntry>.Empty, cancellationToken: cancellationToken).ConfigureAwait(false);
            var accounts = await new MutableCollection<Account>(database, AccountsCollections.Accounts, ownerContext, clock)
                .FindAsync(FilterDefinition<Account>.Empty, cancellationToken: cancellationToken).ConfigureAwait(false);
            var entries = await new AppendOnlyCollection<AccountsJournalEntry>(database, AccountsCollections.Journal, ownerContext)
                .FindAsync(FilterDefinition<AccountsJournalEntry>.Empty, cancellationToken: cancellationToken).ConfigureAwait(false);

            return (new BudgetDocuments(settings.SingleOrDefault(), buckets, journal), new AccountsDocuments(accounts, entries), null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return (null, null, exception.GetType().Name);
        }
    }

    private void Print(IEnumerable<CheckOutcome> checks)
    {
        foreach (var check in checks)
        {
            output.WriteLine(check.Passed ? $"  [pass] {check.Name}" : $"  [FAIL] {check.Name}" + (check.Detail is null ? string.Empty : $": {check.Detail}"));
        }
    }

    private sealed class FixedOwnerContext(OwnerId owner) : IOwnerContext
    {
        public OwnerId OwnerId { get; } = owner;
    }

    // Budget's documents or head changed between the read and the commit: the app wrote meanwhile. It aborts the transaction and refuses the owner.
    private sealed class LedgerChangedException(string message) : InvalidOperationException(message);
}
