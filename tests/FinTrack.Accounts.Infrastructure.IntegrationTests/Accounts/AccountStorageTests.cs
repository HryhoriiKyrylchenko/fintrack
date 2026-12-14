// Copy of FinTrack.Budget.Infrastructure.IntegrationTests.Accounts.AccountStorageTests; step 17 deletes the Budget original.
using System.Reflection;
using FinTrack.Accounts.Application;
using FinTrack.Accounts.Domain.Accounts;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Tests.Common;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;

namespace FinTrack.Accounts.Infrastructure.IntegrationTests.Accounts;

/// <summary>
/// The stored format of <see cref="Account"/> in <c>accounts_accounts</c> (plan 2 C2, step 3; Budget's shape, plan 2 C22), element by element. It is permanent
/// (ARCHITECTURE 2.2). Every element is required (an account always has a name); reading is strict.
/// </summary>
public sealed class AccountStorageTests(AccountsFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Account_HasThePinnedShape()
    {
        var owner = AccountsFixture.NewOwner();
        var account = Account.Create(NewId(), owner, "Main bank", Currency.Pln, AccountKind.Bank, []).Value;
        await CommitAsync(owner, account);

        var raw = await RawAsync(owner, account.Id);

        raw.ShouldBe(new BsonDocument
        {
            { "_id", Uuid(account.Id) },
            { "ownerId", Uuid(owner.Value) },
            { "schemaVersion", 1 },
            { "version", 1L },
            { "createdAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
            { "updatedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
            { "name", "Main bank" },
            { "currency", "PLN" },
            { "kind", "Bank" },
            { "status", "Active" },
        });
        raw.Names.ShouldBe(["_id", "ownerId", "schemaVersion", "version", "createdAt", "updatedAt", "name", "currency", "kind", "status"]);
    }

    [Fact]
    public async Task StoredAccounts_ReadBackEqual_AnArchivedOneIncluded()
    {
        var owner = AccountsFixture.NewOwner();
        var bank = Account.Create(NewId(), owner, "Main bank", Currency.Pln, AccountKind.Bank, []).Value;
        var cash = Account.Create(NewId(), owner, "Wallet", Currency.Eur, AccountKind.Cash, []).Value;
        var other = Account.Create(NewId(), owner, "Broker cash", Currency.Usd, AccountKind.Other, []).Value.Archive(null).Value;
        await CommitAsync(owner, bank, cash, other);

        var read = (await ReadAsync(owner)).ToDictionary(account => account.Id);

        read[bank.Id].HasDefinition("Main bank", Currency.Pln, AccountKind.Bank).ShouldBeTrue();
        read[cash.Id].HasDefinition("Wallet", Currency.Eur, AccountKind.Cash).ShouldBeTrue();
        read[other.Id].HasDefinition("Broker cash", Currency.Usd, AccountKind.Other).ShouldBeTrue();
        read[other.Id].Status.ShouldBe(AccountStatus.Archived);
        read[bank.Id].AccountId.ShouldBe(bank.AccountId);
        read.Values.ShouldAllBe(account => account.Version == 1 && account.OwnerId == owner && account.SchemaVersion == Account.CurrentSchemaVersion);
    }

    [Fact]
    public async Task StoredAccount_WrittenByHand_IsRead()
    {
        var owner = AccountsFixture.NewOwner();
        await fixture.Raw(AccountsCollections.Accounts).InsertOneAsync(ValidDocument(owner), cancellationToken: Cancellation);

        var account = (await ReadAsync(owner)).ShouldHaveSingleItem();

        (account.Name, account.Currency, account.Kind, account.Status, account.Version).ShouldBe(("Main bank", Currency.Pln, AccountKind.Bank, AccountStatus.Active, 3L));
    }

    [Theory]
    [InlineData("an unknown element", "colour", "blue")]
    [InlineData("an unknown kind", "kind", "Brokerage")]
    [InlineData("a kind in another case", "kind", "bank")]
    [InlineData("a kind as a number", "kind", 0)]
    [InlineData("an unknown status", "status", "Closed")]
    [InlineData("a status in another case", "status", "archived")]
    [InlineData("an unregistered currency", "currency", "XYZ")]
    public async Task StoredDocument_ThatDoesNotFitTheFormat_FailsToRead(string reason, string element, object value)
    {
        var owner = AccountsFixture.NewOwner();
        var document = ValidDocument(owner);
        document[element] = BsonValue.Create(value);
        await fixture.Raw(AccountsCollections.Accounts).InsertOneAsync(document, cancellationToken: Cancellation);

        await Should.ThrowAsync<FormatException>(() => ReadAsync(owner), reason);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("currency")]
    [InlineData("kind")]
    [InlineData("status")]
    [InlineData("schemaVersion")]
    [InlineData("createdAt")]
    [InlineData("updatedAt")]
    [InlineData("version")]
    public async Task StoredDocument_WithoutARequiredElement_FailsToRead(string element)
    {
        var owner = AccountsFixture.NewOwner();
        var document = ValidDocument(owner);
        document.Remove(element);
        await fixture.Raw(AccountsCollections.Accounts).InsertOneAsync(document, cancellationToken: Cancellation);

        await Should.ThrowAsync<BsonSerializationException>(() => ReadAsync(owner));
    }

    [Fact]
    public void Mapping_StoresEveryProperty_ExceptTheComputedId()
    {
        AccountsMongoMapping.Register();
        var mapped = BsonClassMap.LookupClassMap(typeof(Account)).AllMemberMaps.Select(member => member.MemberName);

        var properties = typeof(Account).GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Select(property => property.Name)
            .Where(name => name != nameof(Account.AccountId));

        mapped.ShouldBe(properties, ignoreOrder: true);
    }

    [Fact]
    public async Task Accounts_HaveNoIndexBesideTheId_SoTwoWithOneName_AreLeftToTheDomain()
    {
        var owner = AccountsFixture.NewOwner();
        var accounts = fixture.Raw(AccountsCollections.Accounts);
        await accounts.InsertOneAsync(ValidDocument(owner), cancellationToken: Cancellation);
        await accounts.InsertOneAsync(ValidDocument(owner), cancellationToken: Cancellation);

        using var cursor = await accounts.Indexes.ListAsync(Cancellation);
        (await cursor.ToListAsync(Cancellation)).Select(index => index["name"].AsString).ShouldBe(["_id_"]);
        (await ReadAsync(owner)).Count.ShouldBe(2);
    }

    private async Task CommitAsync(OwnerId owner, params Account[] accounts)
    {
        await using var scope = fixture.ScopeFor(owner);
        var ledger = scope.ServiceProvider.GetRequiredService<ILedger>();
        var version = await ledger.GetVersionAsync(AccountsLedger.Name, Cancellation);
        (await ledger.CommitAsync(new LedgerCommit(AccountsLedger.Name, version, saves: accounts), Cancellation)).IsSuccess.ShouldBeTrue();
    }

    private async Task<IReadOnlyList<Account>> ReadAsync(OwnerId owner)
    {
        await using var scope = fixture.ScopeFor(owner);
        return await scope.ServiceProvider.GetRequiredService<IAccountsStore>().GetAccountsAsync(Cancellation);
    }

    private async Task<BsonDocument> RawAsync(OwnerId owner, Guid id) =>
        await fixture.Raw(AccountsCollections.Accounts)
            .Find(new BsonDocument { { "_id", Uuid(id) }, { "ownerId", Uuid(owner.Value) } })
            .SingleAsync(Cancellation);

    private static AccountId NewId() => AccountId.From(Guid.CreateVersion7());

    private static BsonBinaryData Uuid(Guid value) => new(value, GuidRepresentation.Standard);

    private static BsonDocument ValidDocument(OwnerId owner) => new()
    {
        { "_id", Uuid(Guid.CreateVersion7()) },
        { "ownerId", Uuid(owner.Value) },
        { "schemaVersion", 1 },
        { "version", 3L },
        { "createdAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        { "updatedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        { "name", "Main bank" },
        { "currency", "PLN" },
        { "kind", "Bank" },
        { "status", "Active" },
    };
}
