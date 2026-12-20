using System.Text;
using FinTrack.Api.Accounts;
using FinTrack.Api.Budget;
using FinTrack.Shared.Infrastructure.Mongo;
using FinTrack.Shared.Infrastructure.Owners;
using FinTrack.Shared.Kernel.Ids;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FinTrack.Api.IntegrationTests.Budget;

/// <summary>
/// The window between plan 2 steps 17 and 18 (C23) in the Api, where Accounts' mapping, which also has a type named
/// <c>BalanceObserved</c>, lives beside Budget's: a <c>budget_journal</c> that still holds a stage 2a observation fails Budget's reads
/// (500 through the exception middleware) and its writes, and nothing is written. Creating an account is the one write that still works there.
/// </summary>
public sealed class MigrationWindowFunctionTests(ApiFixture fixture)
{
    private readonly OwnerId owner = OwnerId.From(Guid.NewGuid());

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AStoredBudgetObservation_FailsBudgetsReadsAndWrites_EvenBesideAccountsMapping()
    {
        await using (var scope = await ScopeAsync())
        {
            var settings = JsonRequest("""{"reportingCurrency":"PLN","timeZone":"Etc/UTC","locale":"pl-PL"}""");
            (await ActivatorUtilities.CreateInstance<SaveOwnerSettingsFunction>(scope.ServiceProvider).Run(settings, Cancellation)).ShouldBeOfType<NoContentResult>();
        }

        var database = fixture.Services.GetRequiredService<IMongoDatabase>();
        await database.GetCollection<BsonDocument>("budget_journal").InsertOneAsync(ObservationDocument(), cancellationToken: Cancellation);
        var before = await RawAsync(database);

        await using (var scope = await ScopeAsync())
        {
            var read = await Should.ThrowAsync<BsonSerializationException>(() =>
                ActivatorUtilities.CreateInstance<GetBudgetOverviewFunction>(scope.ServiceProvider).Run(new DefaultHttpContext().Request, Cancellation));
            read.Message.ShouldContain("BalanceObserved");
        }

        await using (var scope = await ScopeAsync())
        {
            var deposit = JsonRequest($$"""{"id":"{{Guid.CreateVersion7()}}","amount":{"amount":"10","currency":"PLN"},"occurredOn":"2026-01-01","unallocated":"PLN"}""");
            var write = await Should.ThrowAsync<BsonSerializationException>(() => ActivatorUtilities.CreateInstance<AddDepositFunction>(scope.ServiceProvider).Run(deposit, Cancellation));
            write.Message.ShouldContain("BalanceObserved");
        }

        (await RawAsync(database)).ShouldBe(before);
    }

    // The known gap step 18 must handle (its closure check refuses an owner whose accounts_* holds more than the moved documents): Accounts
    // does not read Budget's journal, so creating an account still works in the window and writes to accounts_* only.
    [Fact]
    public async Task TheKnownGap_CreatingAnAccountInTheWindow_Succeeds_AndWritesOnlyToAccounts()
    {
        var database = fixture.Services.GetRequiredService<IMongoDatabase>();
        await database.GetCollection<BsonDocument>("budget_journal").InsertOneAsync(ObservationDocument(), cancellationToken: Cancellation);
        var before = await RawAsync(database, budgetOnly: true);

        await using (var scope = await ScopeAsync())
        {
            var account = JsonRequest($$"""{"id":"{{Guid.CreateVersion7()}}","name":"Main bank","currency":"PLN","kind":"Bank"}""");
            (await ActivatorUtilities.CreateInstance<CreateAccountFunction>(scope.ServiceProvider).Run(account, Cancellation)).ShouldBeOfType<NoContentResult>();
        }

        (await RawAsync(database, budgetOnly: true)).ShouldBe(before);
        var accounts = await RawAsync(database, accountsOnly: true);
        accounts.Count.ShouldBe(2);
        (await database.GetCollection<BsonDocument>("accounts_accounts").CountDocumentsAsync(new BsonDocument("ownerId", Uuid(owner.Value)), cancellationToken: Cancellation)).ShouldBe(1);
        (await database.GetCollection<BsonDocument>("accounts_ledger_heads").CountDocumentsAsync(new BsonDocument("ownerId", Uuid(owner.Value)), cancellationToken: Cancellation)).ShouldBe(1);
    }

    // A BalanceObserved exactly as Budget's mapping stored it in stage 2a (plan 2 C3).
    private BsonDocument ObservationDocument() => new()
    {
        { "_id", Uuid(Guid.CreateVersion7()) },
        { "type", "BalanceObserved" },
        { "ownerId", Uuid(owner.Value) },
        { "schemaVersion", 1 },
        { "recordedAt", new BsonDateTime(new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc)) },
        { "occurredOn", "2026-01-01" },
        { "tags", new BsonArray() },
        { "source", "Manual" },
        { "accountId", Uuid(Guid.CreateVersion7()) },
        { "balance", new BsonDocument { { "amount", new BsonDecimal128(75.00m) }, { "currency", "PLN" } } },
    };

    // Everything stored for the owner in Budget's and Accounts' collections.
    private async Task<List<BsonDocument>> RawAsync(IMongoDatabase database, bool budgetOnly = false, bool accountsOnly = false)
    {
        var filter = new BsonDocument("ownerId", Uuid(owner.Value));
        var documents = new List<BsonDocument>();
        var collections = new[] { "budget_settings", "budget_buckets", "budget_journal", "budget_ledger_heads", "accounts_accounts", "accounts_journal", "accounts_ledger_heads" }
            .Where(collection => !(budgetOnly && collection.StartsWith("accounts_", StringComparison.Ordinal))
                && !(accountsOnly && collection.StartsWith("budget_", StringComparison.Ordinal)));
        foreach (var collection in collections)
        {
            documents.AddRange(await database.GetCollection<BsonDocument>(collection).Find(filter).Sort(new BsonDocument("_id", 1)).ToListAsync(Cancellation));
        }

        return documents;
    }

    // What the worker middleware does per request: indexes once, then the owner.
    private async Task<AsyncServiceScope> ScopeAsync()
    {
        await fixture.Services.GetRequiredService<MongoIndexRunner>().EnsureCreatedAsync(Cancellation);
        var scope = fixture.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ScopedOwnerContext>().Set(owner);
        return scope;
    }

    private static HttpRequest JsonRequest(string json)
    {
        var request = new DefaultHttpContext().Request;
        request.ContentType = "application/json";
        request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return request;
    }

    private static BsonBinaryData Uuid(Guid value) => new(value, GuidRepresentation.Standard);
}
