using FinTrack.Accounts.Infrastructure;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Budget.Infrastructure;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Tests.Common;
using FinTrack.Tools.Migrate.AccountsFromBudget;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FinTrack.Tools.IntegrationTests;

/// <summary>
/// The verb <c>accounts-from-budget</c> (plan 2 C23) on a stage 2a database of two owners: the dry run writes nothing; an apply moves exactly
/// the accounts, the observations and their reversals, verbatim, raises Budget's head by one and creates the Accounts head at 1, and proves it;
/// a second run does nothing; a closure failure refuses that owner only; a failure inside the transaction leaves both sides as they were.
/// </summary>
public sealed class AccountsFromBudgetMigrationTests : IAsyncLifetime
{
    private static readonly string[] HeadElements = ["_id", "ownerId", "schemaVersion", "version", "createdAt", "updatedAt"];

    private readonly StageTwoADatabase database = new();
    private SeededOwner first = null!;
    private SeededOwner second = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await database.InitializeAsync(Cancellation);
        first = await database.SeedOwnerAsync(Cancellation);
        second = await database.SeedOwnerAsync(Cancellation);
    }

    public async ValueTask DisposeAsync() => await database.DisposeAsync();

    [Fact]
    public async Task ADryRun_WritesNothing_AndReportsEachOwnersCountsAndChecks()
    {
        var before = await database.DumpAsync(Cancellation);
        var output = new StringWriter();

        (await database.RunAsync(apply: false, output, Cancellation)).ShouldBe(0);

        (await database.DumpAsync(Cancellation)).ShouldBe(before);
        var report = output.ToString();
        report.ShouldContain($"Owner {first.Owner}:");
        report.ShouldContain($"Owner {second.Owner}:");
        report.ShouldContain("to move: accounts 2, observations 3, reversals 1");
        report.ShouldNotContain("[FAIL]");
        report.ShouldContain("dry run: nothing written.");
        report.ShouldContain("ready 2");
    }

    [Fact]
    public async Task AnApply_MovesExactlyTheSet_Verbatim()
    {
        var budgetBefore = await BudgetDocumentsAsync();

        (await database.RunAsync(apply: true, new StringWriter(), Cancellation)).ShouldBe(0);

        foreach (var owner in new[] { first, second })
        {
            ShouldHoldExactly(await database.FindAsync(AccountsCollections.Accounts, owner.Owner, Cancellation), owner.Accounts);
            ShouldHoldExactly(await database.FindAsync(AccountsCollections.Journal, owner.Owner, Cancellation), owner.Journal);
            (await database.FindAsync(MigrationCollections.BudgetAccounts, owner.Owner, Cancellation)).ShouldBeEmpty();
        }

        // Budget keeps every other document, byte for byte: settings, buckets and the entries that are not observations or their reversals.
        ShouldHoldExactly(await BudgetDocumentsAsync(), budgetBefore.Where(document => !IsMoved(document)).ToList());
    }

    [Fact]
    public async Task AnApply_RaisesBudgetsHeadByOne_AndCreatesTheAccountsHeadAtOne()
    {
        var budgetHead = (await database.FindAsync(MigrationCollections.BudgetHeads, first.Owner, Cancellation)).ShouldHaveSingleItem();
        database.Clock.Advance(TimeSpan.FromMinutes(5));

        (await database.RunAsync(apply: true, new StringWriter(), Cancellation)).ShouldBe(0);

        var now = new BsonDateTime(database.Clock.UtcNow.UtcDateTime);
        var raised = (await database.FindAsync(MigrationCollections.BudgetHeads, first.Owner, Cancellation)).ShouldHaveSingleItem();
        raised["version"].ShouldBe(new BsonInt64(budgetHead["version"].ToInt64() + 1));
        raised["updatedAt"].ShouldBe(now);
        raised.Names.ShouldBe(budgetHead.Names);
        raised.Where(element => element.Name is not ("version" or "updatedAt")).ShouldBe(budgetHead.Where(element => element.Name is not ("version" or "updatedAt")));

        var created = (await database.FindAsync(MigrationCollections.AccountsHeads, first.Owner, Cancellation)).ShouldHaveSingleItem();
        created.Names.ShouldBe(HeadElements);
        created["schemaVersion"].ShouldBe(new BsonInt32(1));
        created["version"].ShouldBe(new BsonInt64(1));
        (created["createdAt"], created["updatedAt"]).ShouldBe((now, now));
        created["_id"].AsBsonBinaryData.SubType.ShouldBe(BsonBinarySubType.UuidStandard);
        (await database.FindAsync(MigrationCollections.AccountsHeads, second.Owner, Cancellation)).ShouldHaveSingleItem()["version"].ShouldBe(new BsonInt64(1));
    }

    [Fact]
    public async Task AnApply_PrintsEveryProofCheckAsPassed()
    {
        var output = new StringWriter();

        (await database.RunAsync(apply: true, output, Cancellation)).ShouldBe(0);

        var report = output.ToString();
        foreach (var check in new[]
        {
            "the remaining Budget documents are byte-identical",
            "the moved documents are in the Accounts collections, byte-identical and nothing else",
            "Budget's ledger version is raised by one, the Accounts ledger version is 1",
            "every moved and remaining document passes strict reading",
            "Budget's state for today is equal before and after",
            "every account's balance on every observed day, and its latest, is equal in the source and the target",
            "a second run finds nothing to move for this owner",
        })
        {
            report.ShouldContain($"[pass] {check}");
        }

        report.ShouldNotContain("[FAIL]");
        report.ShouldContain("migrated 2");
    }

    [Fact]
    public async Task TheOutput_NamesOwnersAndCounts_NeverAmountsNamesOrAccountIds()
    {
        var output = new StringWriter();
        await database.RunAsync(apply: false, output, Cancellation);
        await database.RunAsync(apply: true, output, Cancellation);

        var report = output.ToString();
        report.ShouldContain(first.Owner.ToString());
        foreach (var account in first.Accounts.Concat(second.Accounts))
        {
            report.ShouldNotContain(StageTwoADatabase.Id(account).ToString());
            report.ShouldNotContain(account["name"].AsString);
        }

        // With their decimal point, so an owner ID's hexadecimal digits never match by chance.
        foreach (var amount in new[] { "300.", "200.", "40.", "500." })
        {
            report.ShouldNotContain(amount);
        }
    }

    [Fact]
    public async Task ASecondRun_FindsNothingToMove_AndWritesNothing()
    {
        (await database.RunAsync(apply: true, new StringWriter(), Cancellation)).ShouldBe(0);
        var after = await database.DumpAsync(Cancellation);

        var dryRun = new StringWriter();
        (await database.RunAsync(apply: false, dryRun, Cancellation)).ShouldBe(0);
        var apply = new StringWriter();
        (await database.RunAsync(apply: true, apply, Cancellation)).ShouldBe(0);

        (await database.DumpAsync(Cancellation)).ShouldBe(after);
        dryRun.ToString().ShouldContain("Nothing to move");
        apply.ToString().ShouldContain("Nothing to move");
    }

    [Fact]
    public async Task AMixedGroup_RefusesThatOwner_AndTheOtherOwnerStillMigrates()
    {
        // A Budget entry in the group of two observations: moving the group would split it.
        var deposit = Deposit.Create(StageTwoADatabase.NewEntryId(), first.Owner, first.BucketId, Money.From(10m, Currency.Pln), StageTwoADatabase.Today,
            StageTwoADatabase.Today, new EntryInfo(null, [], EntrySource.Manual, first.Group), database.Clock.UtcNow).Value;
        await database.CommitBudgetAsync(first.Owner, [deposit], [], Cancellation);

        await ShouldRefuseFirstOwnerAsync("[FAIL] every group of a moved entry holds only moved entries: 1 remaining entr(ies) share a group with a moved entry");
    }

    [Fact]
    public async Task AForeignReference_RefusesThatOwner_AndTheOtherOwnerStillMigrates()
    {
        // A Budget reversal of the moved reversal: it would point at an entry no longer in Budget.
        var reversal = Reversal.Create(StageTwoADatabase.NewEntryId(), first.Owner, JournalEntryId.From(StageTwoADatabase.Id(first.Reversals[0])),
            StageTwoADatabase.Today, StageTwoADatabase.Today, EntryInfo.None, database.Clock.UtcNow).Value;
        await database.CommitBudgetAsync(first.Owner, [reversal], [], Cancellation);

        await ShouldRefuseFirstOwnerAsync("[FAIL] no remaining Budget document references a moved ID: 1 document(s) reference a moved ID");
    }

    [Fact]
    public async Task AnObservationOfAnAccountThatDoesNotMove_RefusesThatOwner_AndTheOtherOwnerStillMigrates()
    {
        await database.InsertAsync(BudgetCollections.Journal,
            StageTwoADatabase.ObservationDocument(first.Owner, Guid.CreateVersion7(), Guid.CreateVersion7(), 5.00m, "PLN", StageTwoADatabase.Today), Cancellation);

        await ShouldRefuseFirstOwnerAsync("[FAIL] every moved observation's account is among the moved accounts: 1 observation(s) name an account that does not move");
    }

    [Fact]
    public async Task AccountsCreatedInTheWindow_RefuseThatOwner_NameTheWindowAndTheWayBack_AndTheOtherOwnerStillMigrates()
    {
        // POST /v1/accounts with the build of step 17 before migrating: an account and a head in accounts_* (C23, the window).
        await database.InsertAsync(AccountsCollections.Accounts,
            StageTwoADatabase.AccountDocument(first.Owner, Guid.CreateVersion7(), "Savings bank", "PLN", "Bank", "Active", version: 1), Cancellation);
        await database.InsertAsync(MigrationCollections.AccountsHeads, new BsonDocument
        {
            { "_id", StageTwoADatabase.Uuid(Guid.CreateVersion7()) },
            { "ownerId", StageTwoADatabase.Uuid(first.Owner.Value) },
            { "schemaVersion", 1 },
            { "version", 1L },
            { "createdAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
            { "updatedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        }, Cancellation);

        var report = await ShouldRefuseFirstOwnerAsync(
            "[FAIL] the Accounts collections hold nothing for the owner, or exactly the documents to move: " + ClosureChecks.WindowExplanation);

        report.ShouldContain("POST /v1/accounts");
        report.ShouldContain("restore the backup");
        report.ShouldContain("remove the accounts created in the window");
    }

    [Fact]
    public async Task TheMovedDocumentsAlreadyInAccounts_AreNotCopiedAgain_AndBudgetsCopiesAreRemoved()
    {
        // A repeated run after a crash between the inserts and the deletes (C23): the transaction makes it impossible, the check covers it.
        await database.Raw(AccountsCollections.Accounts).InsertManyAsync(first.Accounts.Select(document => document.DeepClone().AsBsonDocument), cancellationToken: Cancellation);
        await database.Raw(AccountsCollections.Journal).InsertManyAsync(first.Journal.Select(document => document.DeepClone().AsBsonDocument), cancellationToken: Cancellation);

        (await database.RunAsync(apply: true, new StringWriter(), Cancellation)).ShouldBe(0);

        ShouldHoldExactly(await database.FindAsync(AccountsCollections.Accounts, first.Owner, Cancellation), first.Accounts);
        ShouldHoldExactly(await database.FindAsync(AccountsCollections.Journal, first.Owner, Cancellation), first.Journal);
        (await database.FindAsync(MigrationCollections.BudgetAccounts, first.Owner, Cancellation)).ShouldBeEmpty();
        (await database.FindAsync(MigrationCollections.AccountsHeads, first.Owner, Cancellation)).ShouldHaveSingleItem()["version"].ShouldBe(new BsonInt64(1));
    }

    [Fact]
    public async Task AFailureInsideTheTransaction_LeavesBothSidesAsTheyWere_AndTheOtherOwnerStillMigrates()
    {
        var firstBefore = await database.DumpOwnerAsync(first.Owner, Cancellation);
        var output = new StringWriter();

        var exitCode = await database.RunAsync(apply: true, output, Cancellation, insideTransaction: (owner, _) =>
            owner == first.Owner ? throw new InvalidOperationException("Injected fault after every write.") : Task.CompletedTask);

        exitCode.ShouldBe(1);
        (await database.DumpOwnerAsync(first.Owner, Cancellation)).ShouldBe(firstBefore);
        output.ToString().ShouldContain("failed inside the transaction (InvalidOperationException); it was aborted, nothing written for this owner.");
        ShouldHoldExactly(await database.FindAsync(AccountsCollections.Accounts, second.Owner, Cancellation), second.Accounts);
        output.ToString().ShouldContain("migrated 1");
    }

    [Fact]
    public async Task ABudgetCommitAfterTheRead_RefusesThatOwner_WritesNothingForIt_AndTheOtherOwnerStillMigrates()
    {
        var budgetVersion = (await database.FindAsync(MigrationCollections.BudgetHeads, first.Owner, Cancellation)).ShouldHaveSingleItem()["version"].ToInt64();
        List<BsonDocument>? afterTheAppsCommit = null;
        var output = new StringWriter();

        // The app commits a deposit for the first owner after the tool read its documents and before the tool's transaction starts.
        var exitCode = await database.RunAsync(apply: true, output, Cancellation, beforeTransaction: async (owner, token) =>
        {
            if (owner == first.Owner)
            {
                var deposit = Deposit.Create(StageTwoADatabase.NewEntryId(), first.Owner, first.BucketId, Money.From(10m, Currency.Pln), StageTwoADatabase.Today,
                    StageTwoADatabase.Today, EntryInfo.None, database.Clock.UtcNow).Value;
                await database.CommitBudgetAsync(first.Owner, [deposit], [], token);
                afterTheAppsCommit = await database.DumpOwnerAsync(first.Owner, token);

                // Time passes, so the tool's head update could never be a no-op that happens to match what the app wrote.
                database.Clock.Advance(TimeSpan.FromMinutes(1));
            }
        });

        exitCode.ShouldBe(1);
        afterTheAppsCommit.ShouldNotBeNull();
        (await database.DumpOwnerAsync(first.Owner, Cancellation)).ShouldBe(afterTheAppsCommit);
        (await database.FindAsync(MigrationCollections.BudgetHeads, first.Owner, Cancellation)).ShouldHaveSingleItem()["version"].ToInt64().ShouldBe(budgetVersion + 1);
        var report = output.ToString();
        report.ShouldContain($"Owner {first.Owner}:");
        report.ShouldContain("refused: Budget's ledger changed while the tool ran; stop the app and run again. The transaction was aborted, nothing written for this owner.");
        report.ShouldContain("refused 1");
        report.ShouldContain("migrated 1");
        ShouldHoldExactly(await database.FindAsync(AccountsCollections.Journal, second.Owner, Cancellation), second.Journal);
    }

    [Fact]
    public async Task ADeletionAfterTheRead_RefusesThatOwner_AndWritesNothingForIt()
    {
        List<BsonDocument>? afterTheDeletion = null;
        var output = new StringWriter();

        // One account to move disappears after the tool read it: the transaction's delete count no longer matches.
        var exitCode = await database.RunAsync(apply: true, output, Cancellation, beforeTransaction: async (owner, token) =>
        {
            if (owner == first.Owner)
            {
                await database.Raw(MigrationCollections.BudgetAccounts).DeleteOneAsync(new BsonDocument("_id", first.Accounts[0]["_id"]), token);
                afterTheDeletion = await database.DumpOwnerAsync(first.Owner, token);
            }
        });

        exitCode.ShouldBe(1);
        afterTheDeletion.ShouldNotBeNull();
        (await database.DumpOwnerAsync(first.Owner, Cancellation)).ShouldBe(afterTheDeletion);
        output.ToString().ShouldContain("refused: Budget's ledger changed while the tool ran; stop the app and run again.");
        output.ToString().ShouldContain("migrated 1");
    }

    [Fact]
    public async Task ABudgetCommitAfterTheBackupCheck_RefusesThatOwner_AndTheOtherOwnerStillMigrates()
    {
        SeededOwner? written = null;
        List<BsonDocument>? afterTheAppsCommit = null;
        var output = new StringWriter();

        // While the tool works on the first owner it handles, the app commits for the other one: that owner's state is newer than the backup.
        var exitCode = await database.RunAsync(apply: true, output, Cancellation, beforeTransaction: async (owner, token) =>
        {
            if (written is null)
            {
                var other = owner == first.Owner ? second : first;
                written = other;
                var deposit = Deposit.Create(StageTwoADatabase.NewEntryId(), other.Owner, other.BucketId, Money.From(10m, Currency.Pln), StageTwoADatabase.Today,
                    StageTwoADatabase.Today, EntryInfo.None, database.Clock.UtcNow).Value;
                await database.CommitBudgetAsync(other.Owner, [deposit], [], token);
                afterTheAppsCommit = await database.DumpOwnerAsync(other.Owner, token);
            }
        });

        exitCode.ShouldBe(1);
        written.ShouldNotBeNull();
        afterTheAppsCommit.ShouldNotBeNull();
        (await database.DumpOwnerAsync(written.Owner, Cancellation)).ShouldBe(afterTheAppsCommit);
        var report = output.ToString();
        report.ShouldContain("refused: Budget's ledger was written after the backup; stop the app, back up again and run again. Nothing written for this owner.");
        report.ShouldContain("refused 1");
        report.ShouldContain("migrated 1");
    }

    [Fact]
    public async Task ADocumentWithANonUuidId_RefusesThatOwner_NamingOnlyTheFaultsType_AndTheOtherOwnerStillMigrates()
    {
        var account = StageTwoADatabase.AccountDocument(first.Owner, Guid.CreateVersion7(), "Odd bank", "PLN", "Bank", "Active", version: 1);
        account["_id"] = "not-a-uuid";
        await database.InsertAsync(MigrationCollections.BudgetAccounts, account, Cancellation);
        var firstBefore = await database.DumpOwnerAsync(first.Owner, Cancellation);
        var output = new StringWriter();

        (await database.RunAsync(apply: true, output, Cancellation)).ShouldBe(1);

        (await database.DumpOwnerAsync(first.Owner, Cancellation)).ShouldBe(firstBefore);
        var report = output.ToString();
        report.ShouldContain("refused: a stored document of this owner is not in the expected shape (InvalidOperationException); nothing written for this owner.");
        report.ShouldNotContain("not-a-uuid");
        report.ShouldNotContain("Odd bank");
        report.ShouldContain("migrated 1");
        ShouldHoldExactly(await database.FindAsync(AccountsCollections.Journal, second.Owner, Cancellation), second.Journal);
    }

    [Fact]
    public async Task AnApply_GivesTheBackupCheckTheDatabaseAndEveryLedgerHead()
    {
        var check = new AcceptingBackupCheck();
        // Every owner's head as it is before the run: the backup must be of this state. Only Budget has heads in stage 2a.
        var budgetHeads = await database.Raw(MigrationCollections.BudgetHeads).Find(new BsonDocument()).ToListAsync(Cancellation);

        (await database.RunAsync(apply: true, new StringWriter(), Cancellation, check)).ShouldBe(0);

        var (folder, name, heads) = check.Calls.ShouldHaveSingleItem();
        (folder, name).ShouldBe(("C:/backups/2026-01-15_0930", database.Name));
        heads.Count.ShouldBe(2);
        heads.OrderBy(head => head.Id).ShouldBe(budgetHeads
            .Select(head => new LedgerHeadRecord(MigrationCollections.BudgetHeads, StageTwoADatabase.Id(head), head["version"].ToInt64()))
            .OrderBy(head => head.Id));
    }

    [Fact]
    public async Task AnApply_WithARefusedBackup_WritesNothing()
    {
        var before = await database.DumpAsync(Cancellation);
        var output = new StringWriter();

        // The tool's own check, on a folder that does not exist (every refusal: BackupMarkerCheckTests).
        (await database.RunAsync(apply: true, output, Cancellation, new BackupMarkerCheck())).ShouldBe(1);

        (await database.DumpAsync(Cancellation)).ShouldBe(before);
        output.ToString().ShouldContain("Backup refused:");
    }

    [Fact]
    public async Task ADatabaseThatDoesNotExist_IsReported_AndNothingIsCreated()
    {
        var missing = $"fintrack_it_tools_missing_{Guid.NewGuid():N}";
        var output = new StringWriter();

        (await database.Migration(output).RunAsync(new Migrate.MigrateArguments(missing, "unused", Apply: false, BackupFolder: null), Cancellation)).ShouldBe(1);

        output.ToString().ShouldContain("does not exist");
        using var names = await database.Client.ListDatabaseNamesAsync(Cancellation);
        (await names.ToListAsync(Cancellation)).ShouldNotContain(missing);
    }

    // The first owner is refused with nothing written for it; the second owner migrates.
    private async Task<string> ShouldRefuseFirstOwnerAsync(string failure)
    {
        var firstBefore = await database.DumpOwnerAsync(first.Owner, Cancellation);
        var output = new StringWriter();

        (await database.RunAsync(apply: true, output, Cancellation)).ShouldBe(1);

        var report = output.ToString();
        report.ShouldContain(failure);
        report.ShouldContain("refused: nothing written for this owner.");
        report.ShouldContain("refused 1");
        report.ShouldContain("migrated 1");
        (await database.DumpOwnerAsync(first.Owner, Cancellation)).ShouldBe(firstBefore);
        ShouldHoldExactly(await database.FindAsync(AccountsCollections.Journal, second.Owner, Cancellation), second.Journal);
        return report;
    }

    private bool IsMoved(BsonDocument document) =>
        first.Accounts.Concat(first.Journal).Concat(second.Accounts).Concat(second.Journal).Any(moved => moved["_id"] == document["_id"]);

    private async Task<List<BsonDocument>> BudgetDocumentsAsync()
    {
        var documents = new List<BsonDocument>();
        foreach (var owner in new[] { first.Owner, second.Owner })
        {
            foreach (var collection in new[] { BudgetCollections.Settings, BudgetCollections.Buckets, BudgetCollections.Journal, MigrationCollections.BudgetAccounts })
            {
                documents.AddRange(await database.FindAsync(collection, owner, Cancellation));
            }
        }

        return documents;
    }

    // The same documents, each with the same bytes, in any order.
    private static void ShouldHoldExactly(IEnumerable<BsonDocument> actual, IEnumerable<BsonDocument> expected) =>
        actual.Select(document => Convert.ToHexString(document.ToBson())).Order(StringComparer.Ordinal)
            .ShouldBe(expected.Select(document => Convert.ToHexString(document.ToBson())).Order(StringComparer.Ordinal));
}
