using FinTrack.Accounts.Application;
using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Tests.Common;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;

namespace FinTrack.Accounts.Infrastructure.IntegrationTests.Journal;

/// <summary>
/// The Accounts journal in <c>accounts_journal</c> (plan 2 C22, step 16): a reversal keeps Budget's pinned shape, every entry type has a
/// stable stored name, reading is strict, the replay index is on the stored elements, the journal only appends, and the ledger
/// <c>accounts</c> has its own version, apart from Budget's.
/// </summary>
public sealed class AccountsJournalStorageTests(AccountsFixture fixture)
{
    private static readonly DateOnly Day = new(2026, 1, 15);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reversal_HasThePinnedShape()
    {
        var owner = AccountsFixture.NewOwner();
        var target = JournalEntryId.From(Guid.CreateVersion7());
        var reversal = Reversal.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, target, Day, Day, new EntryInfo("Typo", [], EntrySource.Manual), FakeClock.DefaultStart).Value;
        await AppendAsync(owner, reversal);

        var raw = await RawAsync(reversal.Id);

        raw.ShouldBe(new BsonDocument
        {
            { "_id", Uuid(reversal.Id) },
            { "type", "Reversal" },
            { "ownerId", Uuid(owner.Value) },
            { "schemaVersion", 1 },
            { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
            { "occurredOn", "2026-01-15" },
            { "note", "Typo" },
            { "tags", new BsonArray() },
            { "source", "Manual" },
            { "reversedEntryId", Uuid(target.Value) },
        });
        raw.Names.ShouldBe(["_id", "type", "ownerId", "schemaVersion", "recordedAt", "occurredOn", "note", "tags", "source", "reversedEntryId"]);
        (await ReadAsync(owner)).ShouldHaveSingleItem().ShouldBeOfType<Reversal>().HasSameContent(reversal).ShouldBeTrue();
    }

    [Fact]
    public async Task AnEntryWithAGroupAndAnExternalId_WrittenByHand_IsRead()
    {
        // Accounts never writes an external ID yet (imports come later), but the element is optional by design, as in Budget.
        var owner = AccountsFixture.NewOwner();
        var group = Guid.CreateVersion7();
        var document = ReversalDocument(owner);
        document.InsertAt(8, new BsonElement("groupId", Uuid(group)));
        document.InsertAt(10, new BsonElement("externalId", "bank-42"));
        await fixture.Raw(AccountsCollections.Journal).InsertOneAsync(document, cancellationToken: Cancellation);

        var read = (await ReadAsync(owner)).ShouldHaveSingleItem().ShouldBeOfType<Reversal>();

        (read.GroupId, read.ExternalId).ShouldBe(((Guid?)group, "bank-42"));
    }

    [Fact]
    public void EveryEntryType_HasAnExplicitStableName()
    {
        AccountsMongoMapping.Register();

        var entryTypes = typeof(AccountsJournalEntry).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(AccountsJournalEntry)) && !type.IsAbstract)
            .ToList();

        entryTypes.ShouldBe([typeof(BalanceObserved), typeof(Reversal)], ignoreOrder: true);
        foreach (var type in entryTypes)
        {
            AccountsMongoMapping.JournalEntryTypes.ShouldContainKey(type, $"{type.Name} needs a stable stored name in AccountsMongoMapping.JournalEntryTypes.");
            BsonClassMap.IsClassMapRegistered(type).ShouldBeTrue($"{type.Name} needs a class map.");
            BsonClassMap.LookupClassMap(type).Discriminator.ShouldBe(AccountsMongoMapping.JournalEntryTypes[type]);
        }

        // The names Budget stored them under (plan 2 C23: the migration copies documents unchanged).
        AccountsMongoMapping.JournalEntryTypes.Values.ShouldBe(["BalanceObserved", "Reversal"], ignoreOrder: true);
    }

    [Theory]
    [InlineData("an unknown type", "type", "Deposit")]
    [InlineData("a type in another case", "type", "reversal")]
    [InlineData("an unknown element", "bucketId", null)]
    public async Task StoredReversal_ThatDoesNotFitTheFormat_FailsToRead(string reason, string element, string? value)
    {
        var owner = AccountsFixture.NewOwner();
        var document = ReversalDocument(owner);
        document[element] = value is null ? Uuid(Guid.CreateVersion7()) : value;
        await fixture.Raw(AccountsCollections.Journal).InsertOneAsync(document, cancellationToken: Cancellation);

        await Should.ThrowAsync<Exception>(() => ReadAsync(owner), reason);
    }

    [Theory]
    [InlineData("type")]
    [InlineData("reversedEntryId")]
    [InlineData("schemaVersion")]
    [InlineData("recordedAt")]
    [InlineData("occurredOn")]
    [InlineData("tags")]
    [InlineData("source")]
    public async Task StoredReversal_WithoutARequiredElement_FailsToRead(string element)
    {
        var owner = AccountsFixture.NewOwner();
        var document = ReversalDocument(owner);
        document.Remove(element);
        await fixture.Raw(AccountsCollections.Journal).InsertOneAsync(document, cancellationToken: Cancellation);

        await Should.ThrowAsync<Exception>(() => ReadAsync(owner));
    }

    [Fact]
    public async Task ReplayIndex_IsOnTheStoredElements_AndTheJournalHasNoOther()
    {
        using var cursor = await fixture.Raw(AccountsCollections.Journal).Indexes.ListAsync(Cancellation);
        var indexes = await cursor.ToListAsync(Cancellation);

        indexes.Select(index => index["name"].AsString).ShouldBe(["_id_", "replay_order"], ignoreOrder: true);
        indexes.Single(candidate => candidate["name"] == "replay_order")["key"].AsBsonDocument
            .ShouldBe(new BsonDocument { { "ownerId", 1 }, { "occurredOn", 1 }, { "recordedAt", 1 }, { "_id", 1 } });
    }

    [Fact]
    public async Task Journal_HasNoWayToChangeAnEntry_OnlyToAppend()
    {
        var owner = AccountsFixture.NewOwner();
        var account = Account.Create(AccountId.From(Guid.CreateVersion7()), owner, "Main bank", Currency.Pln, AccountKind.Bank, [], AccountPurpose.Savings).Value;
        var observed = Observation(owner, account, 5m);
        await AppendAsync(owner, observed);

        // The same ID again is a conflict, never a second copy or a replacement (invariants 3 and 13).
        await using var scope = fixture.ScopeFor(owner);
        var ledger = scope.ServiceProvider.GetRequiredService<ILedger>();
        var version = await ledger.GetVersionAsync(AccountsLedger.Name, Cancellation);
        var changed = Observation(owner, account, 6m, observed.Id);
        (await ledger.CommitAsync(new LedgerCommit(AccountsLedger.Name, version, appends: [changed]), Cancellation)).IsFailed.ShouldBeTrue();

        (await ReadAsync(owner)).ShouldHaveSingleItem().ShouldBeOfType<BalanceObserved>().Balance.ShouldBe(Money.From(5m, Currency.Pln));
    }

    [Fact]
    public async Task TheAccountsLedger_HasItsOwnVersion_ApartFromBudgets()
    {
        var owner = AccountsFixture.NewOwner();
        var account = Account.Create(AccountId.From(Guid.CreateVersion7()), owner, "Main bank", Currency.Pln, AccountKind.Bank, [], AccountPurpose.Savings).Value;
        await AppendAsync(owner, Observation(owner, account, 5m));
        await AppendAsync(owner, Observation(owner, account, 6m));

        await using var scope = fixture.ScopeFor(owner);
        var ledger = scope.ServiceProvider.GetRequiredService<ILedger>();
        (await ledger.GetVersionAsync(AccountsLedger.Name, Cancellation)).ShouldBe(2);
        (await ledger.GetVersionAsync(Budget.Application.BudgetLedger.Name, Cancellation)).ShouldBe(0);
        (await fixture.Raw(Budget.Infrastructure.BudgetCollections.Journal)
            .CountDocumentsAsync(new BsonDocument("ownerId", Uuid(owner.Value)), cancellationToken: Cancellation)).ShouldBe(0);
    }

    [Fact]
    public async Task TheJournal_IsReadInReplayOrder_NotInTheOrderItWasStoredOrByID()
    {
        // ARCHITECTURE 4.2: the day it happened, then when it was recorded, then the ID. The stored order and the ID order both differ.
        var owner = AccountsFixture.NewOwner();
        var account = Account.Create(AccountId.From(Guid.CreateVersion7()), owner, "Main bank", Currency.Pln, AccountKind.Bank, [], AccountPurpose.Savings).Value;
        var late = Day.AddDays(5);
        var lowId = Guid.CreateVersion7(FakeClock.DefaultStart);
        var highId = Guid.CreateVersion7(FakeClock.DefaultStart.AddMinutes(10));
        var storedFirst = Dated(owner, account, 1m, late, FakeClock.DefaultStart, Guid.CreateVersion7(FakeClock.DefaultStart.AddMinutes(5)));
        var storedSecond = Dated(owner, account, 2m, Day, FakeClock.DefaultStart.AddMinutes(2), lowId);
        var storedThird = Dated(owner, account, 3m, Day, FakeClock.DefaultStart.AddMinutes(1), highId);
        await AppendAsync(owner, storedFirst);
        await AppendAsync(owner, storedSecond);
        await AppendAsync(owner, storedThird);

        var read = await ReadAsync(owner);

        read.Select(entry => entry.Id).ShouldBe([storedThird.Id, storedSecond.Id, storedFirst.Id]);
    }

    private static BalanceObserved Dated(OwnerId owner, Account account, decimal balance, DateOnly occurredOn, DateTimeOffset recordedAt, Guid id) =>
        BalanceObserved.Create(JournalEntryId.From(id), owner, account, Money.From(balance, Currency.Pln), occurredOn, Day.AddDays(10), EntryInfo.None, recordedAt).Value;

    private static BalanceObserved Observation(OwnerId owner, Account account, decimal balance, Guid? id = null) =>
        BalanceObserved.Create(JournalEntryId.From(id ?? Guid.CreateVersion7()), owner, account, Money.From(balance, Currency.Pln), Day, Day, EntryInfo.None, FakeClock.DefaultStart).Value;

    private async Task AppendAsync(OwnerId owner, params AccountsJournalEntry[] entries)
    {
        await using var scope = fixture.ScopeFor(owner);
        var ledger = scope.ServiceProvider.GetRequiredService<ILedger>();
        var version = await ledger.GetVersionAsync(AccountsLedger.Name, Cancellation);
        (await ledger.CommitAsync(new LedgerCommit(AccountsLedger.Name, version, appends: entries), Cancellation)).IsSuccess.ShouldBeTrue();
    }

    private async Task<IReadOnlyList<AccountsJournalEntry>> ReadAsync(OwnerId owner)
    {
        await using var scope = fixture.ScopeFor(owner);
        return await scope.ServiceProvider.GetRequiredService<IAccountsStore>().GetJournalAsync(Cancellation);
    }

    private async Task<BsonDocument> RawAsync(Guid id) =>
        await fixture.Raw(AccountsCollections.Journal).Find(new BsonDocument("_id", Uuid(id))).SingleAsync(Cancellation);

    private static BsonBinaryData Uuid(Guid value) => new(value, GuidRepresentation.Standard);

    private static BsonDocument ReversalDocument(OwnerId owner) => new()
    {
        { "_id", Uuid(Guid.CreateVersion7()) },
        { "type", "Reversal" },
        { "ownerId", Uuid(owner.Value) },
        { "schemaVersion", 1 },
        { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        { "occurredOn", "2026-01-15" },
        { "note", "Typo" },
        { "tags", new BsonArray() },
        { "source", "Manual" },
        { "reversedEntryId", Uuid(Guid.CreateVersion7()) },
    };
}
