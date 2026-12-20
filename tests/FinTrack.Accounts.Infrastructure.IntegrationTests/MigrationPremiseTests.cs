using FinTrack.Accounts.Application;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Tests.Common;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Moved = FinTrack.Accounts.Domain;

namespace FinTrack.Accounts.Infrastructure.IntegrationTests;

/// <summary>
/// The premise of the one-time migration (plan 2 C23, step 18): a document in the exact shape Budget stored in stage 2a, copied unchanged
/// into an Accounts collection, is read by the Accounts mapping and written again to the same bytes, for an account (active and archived),
/// an observation with and without its optional fields and with an external ID, and a reversal. So the migration can copy documents
/// unchanged, and a replay of the copies gives the balances Budget had.
/// </summary>
/// <remarks>
/// <para>
/// Step 16 proved this with both mappings in one process, each document written by Budget's mapping. Budget no longer maps accounts or
/// observations (step 17), so the stage 2a documents are written here by hand, element for element as Budget's raw-BSON tests pinned them
/// at the merge of step 16.
/// </para>
/// <para>
/// The rewrite is stored and read back, as a document is compared in the database: the server puts <c>_id</c> first on insert, while the
/// serializer writes a journal entry's <c>type</c> before it.
/// </para>
/// </remarks>
public sealed class MigrationPremiseTests(AccountsFixture fixture)
{
    private static readonly DateOnly Day = new(2026, 1, 15);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnAccount_AsBudgetStoredIt_IsRewrittenByAccounts_ToTheSameBytes()
    {
        var owner = AccountsFixture.NewOwner();
        var active = AccountDocument(owner, Guid.CreateVersion7(), "Main bank", "PLN", "Bank", "Active", version: 1);
        var archived = AccountDocument(owner, Guid.CreateVersion7(), "Wallet", "EUR", "Cash", "Archived", version: 2);

        foreach (var document in new[] { active, archived })
        {
            var raw = await CopyAsync(AccountsCollections.Accounts, document);
            (await RewriteAsync<Moved.Accounts.Account>(raw, AccountsCollections.Accounts)).ToBson().ShouldBe(raw.ToBson());
        }
    }

    [Fact]
    public async Task AnObservation_WithItsOptionalFields_IsRewrittenByAccounts_ToTheSameBytes()
    {
        var owner = AccountsFixture.NewOwner();
        var document = ObservationDocument(owner, Guid.CreateVersion7(), Guid.CreateVersion7(), 1250.40m, Day.AddDays(-1));
        document.InsertAt(document.IndexOfName("tags"), new BsonElement("note", "Statement"));
        document["tags"] = new BsonArray { "bank", "month end" };
        document.InsertAt(document.IndexOfName("source"), new BsonElement("groupId", Uuid(Guid.CreateVersion7())));

        var raw = await CopyAsync(AccountsCollections.Journal, document);

        (await RewriteAsync<Moved.Journal.AccountsJournalEntry>(raw, AccountsCollections.Journal)).ToBson().ShouldBe(raw.ToBson());
        Read<Moved.Journal.AccountsJournalEntry>(raw).ShouldBeOfType<Moved.Journal.BalanceObserved>().Balance.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture).ShouldBe("1250.40");
    }

    [Fact]
    public async Task AnObservation_WithoutItsOptionalFields_IsRewrittenByAccounts_ToTheSameBytes()
    {
        var owner = AccountsFixture.NewOwner();
        var raw = await CopyAsync(AccountsCollections.Journal, ObservationDocument(owner, Guid.CreateVersion7(), Guid.CreateVersion7(), 0.00m, Day));

        raw.Names.ShouldNotContain("note");
        raw.Names.ShouldNotContain("groupId");
        (await RewriteAsync<Moved.Journal.AccountsJournalEntry>(raw, AccountsCollections.Journal)).ToBson().ShouldBe(raw.ToBson());
    }

    [Fact]
    public async Task AnObservation_WithAnExternalId_IsRewrittenByAccounts_ToTheSameBytes()
    {
        // Neither context writes an external ID yet; the element is optional by design, so a stored one survives a copy.
        var owner = AccountsFixture.NewOwner();
        var document = ObservationDocument(owner, Guid.CreateVersion7(), Guid.CreateVersion7(), 7.00m, Day);
        document.InsertAt(document.IndexOfName("source") + 1, new BsonElement("externalId", "statement-7"));

        var raw = await CopyAsync(AccountsCollections.Journal, document);

        (await RewriteAsync<Moved.Journal.AccountsJournalEntry>(raw, AccountsCollections.Journal)).ToBson().ShouldBe(raw.ToBson());
    }

    [Fact]
    public async Task AReversal_IsRewrittenByAccounts_ToTheSameBytes()
    {
        var owner = AccountsFixture.NewOwner();
        var observed = Guid.CreateVersion7();
        var document = ReversalDocument(owner, Guid.CreateVersion7(), observed, Day);
        document.InsertAt(document.IndexOfName("tags"), new BsonElement("note", "Typo"));
        document["tags"] = new BsonArray { "fix" };

        var raw = await CopyAsync(AccountsCollections.Journal, document);

        (await RewriteAsync<Moved.Journal.AccountsJournalEntry>(raw, AccountsCollections.Journal)).ToBson().ShouldBe(raw.ToBson());
        Read<Moved.Journal.AccountsJournalEntry>(raw).ShouldBeOfType<Moved.Journal.Reversal>().ReversedEntryId.Value.ShouldBe(observed);
    }

    [Fact]
    public async Task DocumentsCopiedUnchanged_ReplayInAccounts_ToTheBalancesBudgetHad()
    {
        // What step 18 will do, in miniature: copy the account and its entries as they are, then replay them in Accounts. In stage 2a Budget
        // answered: nothing before the first observation, then 300.00 from that day on, because the second observation is reversed.
        var owner = AccountsFixture.NewOwner();
        var account = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();
        await CopyAsync(AccountsCollections.Accounts, AccountDocument(owner, account, "Main bank", "PLN", "Bank", "Active", version: 1));
        await CopyAsync(AccountsCollections.Journal, ObservationDocument(owner, Guid.CreateVersion7(), account, 300.00m, Day.AddDays(-3)));
        await CopyAsync(AccountsCollections.Journal, ObservationDocument(owner, second, account, 200.00m, Day.AddDays(-1)));
        await CopyAsync(AccountsCollections.Journal, ReversalDocument(owner, Guid.CreateVersion7(), second, Day));

        await using var scope = fixture.ScopeFor(owner);
        var snapshot = (await scope.ServiceProvider.GetRequiredService<AccountsStateLoader>().LoadAsync(Cancellation)).Value;
        for (var day = Day.AddDays(-4); day <= Day; day = day.AddDays(1))
        {
            var balance = snapshot.State.AccountBalanceOn(Moved.Accounts.AccountId.From(account), day);
            if (day < Day.AddDays(-3))
            {
                balance.ShouldBeNull($"on {day}");
            }
            else
            {
                (balance?.Balance, balance?.ObservedOn).ShouldBe(((Money?)Money.From(300m, Currency.Pln), (DateOnly?)Day.AddDays(-3)), $"on {day}");
            }
        }
    }

    // Read with the Accounts mapping, written again with it through the nominal type (so a journal entry writes "type"), stored in place of
    // the copy, and read back as the database holds it.
    private async Task<BsonDocument> RewriteAsync<TDocument>(BsonDocument raw, string collection)
    {
        var value = Read<TDocument>(raw);
        var rewritten = new BsonDocument();
        using (var writer = new BsonDocumentWriter(rewritten))
        {
            BsonSerializer.Serialize(writer, typeof(TDocument), value);
        }

        var target = fixture.Raw(collection);
        var id = new BsonDocument("_id", raw["_id"]);
        await target.ReplaceOneAsync(id, rewritten, cancellationToken: Cancellation);
        return await target.Find(id).SingleAsync(Cancellation);
    }

    private static TDocument Read<TDocument>(BsonDocument raw) => BsonSerializer.Deserialize<TDocument>(raw);

    // Copies a stage 2a document unchanged into an Accounts collection and returns it as the database holds it.
    private async Task<BsonDocument> CopyAsync(string collection, BsonDocument document)
    {
        await fixture.Raw(collection).InsertOneAsync(document, cancellationToken: Cancellation);
        return await fixture.Raw(collection).Find(new BsonDocument("_id", document["_id"])).SingleAsync(Cancellation);
    }

    // The stage 2a shapes, as Budget's raw-BSON tests pinned them (budget_accounts, and BalanceObserved and Reversal in budget_journal).
    private static BsonDocument AccountDocument(OwnerId owner, Guid id, string name, string currency, string kind, string status, long version) => new()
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

    private static BsonDocument ObservationDocument(OwnerId owner, Guid id, Guid account, decimal balance, DateOnly occurredOn) => new()
    {
        { "_id", Uuid(id) },
        { "type", "BalanceObserved" },
        { "ownerId", Uuid(owner.Value) },
        { "schemaVersion", 1 },
        { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        { "occurredOn", occurredOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) },
        { "tags", new BsonArray() },
        { "source", "Manual" },
        { "accountId", Uuid(account) },
        { "balance", new BsonDocument { { "amount", new BsonDecimal128(balance) }, { "currency", "PLN" } } },
    };

    private static BsonDocument ReversalDocument(OwnerId owner, Guid id, Guid reversed, DateOnly occurredOn) => new()
    {
        { "_id", Uuid(id) },
        { "type", "Reversal" },
        { "ownerId", Uuid(owner.Value) },
        { "schemaVersion", 1 },
        { "recordedAt", new BsonDateTime(FakeClock.DefaultStart.UtcDateTime) },
        { "occurredOn", occurredOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) },
        { "tags", new BsonArray() },
        { "source", "Manual" },
        { "reversedEntryId", Uuid(reversed) },
    };

    private static BsonBinaryData Uuid(Guid value) => new(value, GuidRepresentation.Standard);
}
