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
using MongoDB.Driver;

namespace FinTrack.Accounts.Infrastructure.IntegrationTests.Journal;

/// <summary>
/// The stored format of <c>BalanceObserved</c> (ARCHITECTURE 2.2, 4.2, plan 2 C3), element by element and in order: the common fields,
/// then the account and the balance with its currency's scale; strict reading.
/// </summary>
public sealed class BalanceObservedStorageTests(AccountsFixture fixture)
{
    private static readonly DateOnly Day = new(2026, 1, 15);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BalanceObserved_HasThePinnedShape()
    {
        var owner = AccountsFixture.NewOwner();
        var account = Account.Create(AccountId.From(Guid.CreateVersion7()), owner, "Main bank", Currency.Pln, AccountKind.Bank, [], AccountPurpose.Savings).Value;
        var group = Guid.CreateVersion7();
        var observed = BalanceObserved.Create(NewId(), owner, account, Money.From(1250.4m, Currency.Pln), Day.AddDays(-1), Day,
            new EntryInfo("Statement", ["bank"], EntrySource.Manual, group), FakeClock.DefaultStart).Value;
        await AppendAsync(owner, observed);

        var raw = await RawAsync(observed.Id);

        raw.ShouldBe(new BsonDocument
        {
            { "_id", Uuid(observed.Id) },
            { "type", "BalanceObserved" },
            { "ownerId", Uuid(owner.Value) },
            { "schemaVersion", 1 },
            { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
            { "occurredOn", "2026-01-14" },
            { "note", "Statement" },
            { "tags", new BsonArray { "bank" } },
            { "groupId", Uuid(group) },
            { "source", "Manual" },
            { "accountId", Uuid(account.Id) },
            { "balance", new BsonDocument { { "amount", new BsonDecimal128(1250.40m) }, { "currency", "PLN" } } },
        });
        raw.Names.ShouldBe(["_id", "type", "ownerId", "schemaVersion", "recordedAt", "occurredOn", "note", "tags", "groupId", "source", "accountId", "balance"]);
        (await ReadAsync(owner)).OfType<BalanceObserved>().ShouldHaveSingleItem().HasSameContent(observed).ShouldBeTrue();
    }

    [Fact]
    public async Task AZeroBalance_IsStoredWithItsScale_AndWithoutTheOptionalElements()
    {
        var owner = AccountsFixture.NewOwner();
        var account = Account.Create(AccountId.From(Guid.CreateVersion7()), owner, "Wallet", Currency.Eur, AccountKind.Cash, [], AccountPurpose.Savings).Value;
        var observed = BalanceObserved.Create(NewId(), owner, account, Money.From(0m, Currency.Eur), Day, Day, EntryInfo.None, FakeClock.DefaultStart).Value;
        await AppendAsync(owner, observed);

        var raw = await RawAsync(observed.Id);

        raw.Names.ShouldBe(["_id", "type", "ownerId", "schemaVersion", "recordedAt", "occurredOn", "tags", "source", "accountId", "balance"]);
        raw["balance"].ShouldBe(new BsonDocument { { "amount", new BsonDecimal128(0.00m) }, { "currency", "EUR" } });
        raw["balance"]["amount"].AsDecimal128.ToString().ShouldBe("0.00");
    }

    [Fact]
    public async Task StoredBalanceObserved_WrittenByHand_IsRead()
    {
        var owner = AccountsFixture.NewOwner();
        var document = ObservationDocument(owner);
        // Accounts never writes an external ID yet (imports come later), but the element is optional by design.
        document.InsertAt(document.IndexOfName("source") + 1, new BsonElement("externalId", "statement-7"));
        await fixture.Raw(AccountsCollections.Journal).InsertOneAsync(document, cancellationToken: Cancellation);

        var read = (await ReadAsync(owner)).ShouldHaveSingleItem().ShouldBeOfType<BalanceObserved>();
        read.AccountId.Value.ShouldBe(document["accountId"].AsBsonBinaryData.ToGuid(GuidRepresentation.Standard));
        read.Balance.ShouldBe(Money.From(75m, Currency.Pln));
        read.OccurredOn.ShouldBe(Day);
        read.ExternalId.ShouldBe("statement-7");

        // Written again, the element keeps its name, value and place.
        var written = read.ToBsonDocument<AccountsJournalEntry>();
        written["externalId"].ShouldBe(new BsonString("statement-7"));
        written.IndexOfName("externalId").ShouldBe(written.IndexOfName("source") + 1);
    }

    [Theory]
    [InlineData("accountId")]
    [InlineData("balance")]
    [InlineData("occurredOn")]
    [InlineData("tags")]
    [InlineData("source")]
    public async Task StoredBalanceObserved_WithoutARequiredElement_FailsToRead(string element)
    {
        var owner = AccountsFixture.NewOwner();
        var document = ObservationDocument(owner);
        document.Remove(element);
        await fixture.Raw(AccountsCollections.Journal).InsertOneAsync(document, cancellationToken: Cancellation);

        await Should.ThrowAsync<Exception>(() => ReadAsync(owner));
    }

    [Theory]
    [InlineData("an unknown element", "bucketId")]
    [InlineData("a type in another case", "type")]
    [InlineData("an unregistered currency", "balance")]
    public async Task StoredBalanceObserved_ThatDoesNotFitTheFormat_FailsToRead(string reason, string element)
    {
        var owner = AccountsFixture.NewOwner();
        var document = ObservationDocument(owner);
        BsonValue value = element switch
        {
            "type" => "balanceObserved",
            "balance" => new BsonDocument { { "amount", new BsonDecimal128(75.00m) }, { "currency", "XYZ" } },
            _ => Uuid(Guid.CreateVersion7()),
        };
        document[element] = value;
        await fixture.Raw(AccountsCollections.Journal).InsertOneAsync(document, cancellationToken: Cancellation);

        await Should.ThrowAsync<Exception>(() => ReadAsync(owner), reason);
    }

    private static JournalEntryId NewId() => JournalEntryId.From(Guid.CreateVersion7());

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

    private static BsonDocument ObservationDocument(OwnerId owner) => new()
    {
        { "_id", Uuid(Guid.CreateVersion7()) },
        { "type", "BalanceObserved" },
        { "ownerId", Uuid(owner.Value) },
        { "schemaVersion", 1 },
        { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        { "occurredOn", "2026-01-15" },
        { "tags", new BsonArray() },
        { "source", "Manual" },
        { "accountId", Uuid(Guid.CreateVersion7()) },
        { "balance", new BsonDocument { { "amount", new BsonDecimal128(75.00m) }, { "currency", "PLN" } } },
    };
}
