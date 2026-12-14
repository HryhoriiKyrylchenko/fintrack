using FinTrack.Accounts.Application;
using FinTrack.Budget.Application;
using FinTrack.Budget.Infrastructure;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Tests.Common;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using BudgetAccounts = FinTrack.Budget.Domain.Accounts;
using BudgetJournal = FinTrack.Budget.Domain.Journal;
using Moved = FinTrack.Accounts.Domain;

namespace FinTrack.Accounts.Infrastructure.IntegrationTests;

/// <summary>
/// The premise of the one-time migration (plan 2 C23, step 18), proven in one process with both mappings registered (decided point 6): a
/// document written by Budget's mapping, read by the Accounts mapping and written again to the Accounts collection, gives the same bytes,
/// for an account, an observation with and without its optional fields, and a reversal. So the migration can copy documents unchanged,
/// and a replay of the copies gives the same balances.
/// </summary>
/// <remarks>
/// The rewrite is stored and read back, as a document is compared in the database: the server puts <c>_id</c> first on insert, while the
/// serializer writes a journal entry's <c>type</c> before it.
/// </remarks>
public sealed class MigrationPremiseTests(AccountsFixture fixture)
{
    private static readonly DateOnly Day = new(2026, 1, 15);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnAccount_WrittenByBudget_IsRewrittenByAccounts_ToTheSameBytes()
    {
        var owner = AccountsFixture.NewOwner();
        var account = BudgetAccounts.Account.Create(BudgetAccounts.AccountId.From(Guid.CreateVersion7()), owner, "Main bank", Currency.Pln, BudgetAccounts.AccountKind.Bank, []).Value;
        var archived = BudgetAccounts.Account.Create(BudgetAccounts.AccountId.From(Guid.CreateVersion7()), owner, "Wallet", Currency.Eur, BudgetAccounts.AccountKind.Cash, []).Value
            .Archive(null).Value;
        await CommitToBudgetAsync(owner, saves: [account, archived]);

        foreach (var id in new[] { account.Id, archived.Id })
        {
            var raw = await RawAsync(BudgetCollections.Accounts, id);
            (await RewriteAsync<Moved.Accounts.Account>(raw, AccountsCollections.Accounts)).ToBson().ShouldBe(raw.ToBson());
        }
    }

    [Fact]
    public async Task AnObservation_WithItsOptionalFields_IsRewrittenByAccounts_ToTheSameBytes()
    {
        var owner = AccountsFixture.NewOwner();
        var account = BudgetAccount(owner);
        var observed = BudgetJournal.BalanceObserved.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, account, Money.From(1250.4m, Currency.Pln), Day.AddDays(-1), Day,
            new EntryInfo("Statement", ["bank", "month end"], EntrySource.Manual, Guid.CreateVersion7()), FakeClock.DefaultStart).Value;
        await CommitToBudgetAsync(owner, appends: [observed]);

        var raw = await RawAsync(BudgetCollections.Journal, observed.Id);

        raw.Names.ShouldContain("note");
        raw.Names.ShouldContain("groupId");
        (await RewriteAsync<Moved.Journal.AccountsJournalEntry>(raw, AccountsCollections.Journal)).ToBson().ShouldBe(raw.ToBson());
        Read<Moved.Journal.AccountsJournalEntry>(raw).ShouldBeOfType<Moved.Journal.BalanceObserved>().Balance.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture).ShouldBe("1250.40");
    }

    [Fact]
    public async Task AnObservation_WithoutItsOptionalFields_IsRewrittenByAccounts_ToTheSameBytes()
    {
        var owner = AccountsFixture.NewOwner();
        var account = BudgetAccount(owner);
        var observed = BudgetJournal.BalanceObserved.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, account, Money.From(0m, Currency.Pln), Day, Day,
            EntryInfo.None, FakeClock.DefaultStart).Value;
        await CommitToBudgetAsync(owner, appends: [observed]);

        var raw = await RawAsync(BudgetCollections.Journal, observed.Id);

        raw.Names.ShouldNotContain("note");
        raw.Names.ShouldNotContain("groupId");
        (await RewriteAsync<Moved.Journal.AccountsJournalEntry>(raw, AccountsCollections.Journal)).ToBson().ShouldBe(raw.ToBson());
    }

    [Fact]
    public async Task AnObservation_WithAnExternalId_IsRewrittenByBothMappings_ToTheSameBytes()
    {
        // Neither context writes an external ID yet; the element is optional by design in both, so a stored one survives a copy.
        var owner = AccountsFixture.NewOwner();
        var account = BudgetAccount(owner);
        var observed = BudgetJournal.BalanceObserved.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, account, Money.From(7m, Currency.Pln), Day, Day,
            EntryInfo.None, FakeClock.DefaultStart).Value;
        await CommitToBudgetAsync(owner, appends: [observed]);
        var raw = await RawAsync(BudgetCollections.Journal, observed.Id);
        raw.InsertAt(raw.IndexOfName("source") + 1, new BsonElement("externalId", "statement-7"));

        (await RewriteAsync<BudgetJournal.JournalEntry>(raw, BudgetCollections.Journal, replace: true)).ToBson().ShouldBe(raw.ToBson());
        (await RewriteAsync<Moved.Journal.AccountsJournalEntry>(raw, AccountsCollections.Journal)).ToBson().ShouldBe(raw.ToBson());
    }

    [Fact]
    public async Task AReversal_IsRewrittenByAccounts_ToTheSameBytes()
    {
        var owner = AccountsFixture.NewOwner();
        var account = BudgetAccount(owner);
        var observed = BudgetJournal.BalanceObserved.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, account, Money.From(30m, Currency.Pln), Day, Day,
            EntryInfo.None, FakeClock.DefaultStart).Value;
        var reversal = BudgetJournal.Reversal.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, observed.EntryId, Day, Day,
            new EntryInfo("Typo", ["fix"], EntrySource.Manual), FakeClock.DefaultStart).Value;
        await CommitToBudgetAsync(owner, appends: [observed, reversal]);

        var raw = await RawAsync(BudgetCollections.Journal, reversal.Id);

        (await RewriteAsync<Moved.Journal.AccountsJournalEntry>(raw, AccountsCollections.Journal)).ToBson().ShouldBe(raw.ToBson());
        Read<Moved.Journal.AccountsJournalEntry>(raw).ShouldBeOfType<Moved.Journal.Reversal>().ReversedEntryId.ShouldBe(observed.EntryId);
    }

    [Fact]
    public async Task DocumentsCopiedUnchanged_ReplayInAccounts_ToTheBalancesBudgetHad()
    {
        // What step 18 will do, in miniature: copy the account and its entries as they are, then replay them in Accounts.
        var owner = AccountsFixture.NewOwner();
        var account = BudgetAccount(owner);
        var first = BudgetJournal.BalanceObserved.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, account, Money.From(300m, Currency.Pln), Day.AddDays(-3), Day,
            EntryInfo.None, FakeClock.DefaultStart).Value;
        var second = BudgetJournal.BalanceObserved.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, account, Money.From(200m, Currency.Pln), Day.AddDays(-1), Day,
            EntryInfo.None, FakeClock.DefaultStart).Value;
        var reversal = BudgetJournal.Reversal.Create(JournalEntryId.From(Guid.CreateVersion7()), owner, second.EntryId, Day, Day, EntryInfo.None, FakeClock.DefaultStart).Value;
        await CommitToBudgetAsync(owner, saves: [account], appends: [first, second, reversal]);

        var filter = new BsonDocument("ownerId", new BsonBinaryData(owner.Value, GuidRepresentation.Standard));
        await fixture.Raw(AccountsCollections.Accounts).InsertManyAsync(
            await fixture.Raw(BudgetCollections.Accounts).Find(filter).ToListAsync(Cancellation), cancellationToken: Cancellation);
        await fixture.Raw(AccountsCollections.Journal).InsertManyAsync(
            await fixture.Raw(BudgetCollections.Journal).Find(filter).ToListAsync(Cancellation), cancellationToken: Cancellation);

        await using var scope = fixture.ScopeFor(owner);
        var snapshot = (await scope.ServiceProvider.GetRequiredService<AccountsStateLoader>().LoadAsync(Cancellation)).Value;
        var budget = (await scope.ServiceProvider.GetRequiredService<BudgetStateLoader>().LoadAsync(Cancellation)).Value;
        for (var day = Day.AddDays(-4); day <= Day; day = day.AddDays(1))
        {
            var moved = snapshot.State.AccountBalanceOn(Moved.Accounts.AccountId.From(account.Id), day);
            var before = budget.StateAsOf(Day).AccountBalanceOn(account.AccountId, day);
            (moved?.Balance, moved?.ObservedOn).ShouldBe((before?.Balance, before?.ObservedOn), $"on {day}");
        }

        snapshot.State.AccountBalanceOn(Moved.Accounts.AccountId.From(account.Id), Day)!.Balance.ShouldBe(Money.From(300m, Currency.Pln));
    }

    private static BudgetAccounts.Account BudgetAccount(OwnerId owner) =>
        BudgetAccounts.Account.Create(BudgetAccounts.AccountId.From(Guid.CreateVersion7()), owner, "Main bank", Currency.Pln, BudgetAccounts.AccountKind.Bank, []).Value;

    // Read with the mapping of TDocument's context, written again with it through the nominal type (so a journal entry writes "type"),
    // stored in the collection (in place of the original when it is the same collection), and read back as the database holds it.
    private async Task<BsonDocument> RewriteAsync<TDocument>(BsonDocument raw, string collection, bool replace = false)
    {
        var value = Read<TDocument>(raw);
        var rewritten = new BsonDocument();
        using (var writer = new BsonDocumentWriter(rewritten))
        {
            BsonSerializer.Serialize(writer, typeof(TDocument), value);
        }

        var target = fixture.Raw(collection);
        var id = new BsonDocument("_id", raw["_id"]);
        if (replace)
        {
            await target.ReplaceOneAsync(id, rewritten, cancellationToken: Cancellation);
        }
        else
        {
            await target.InsertOneAsync(rewritten, cancellationToken: Cancellation);
        }

        return await target.Find(id).SingleAsync(Cancellation);
    }

    private static TDocument Read<TDocument>(BsonDocument raw) => BsonSerializer.Deserialize<TDocument>(raw);

    private async Task CommitToBudgetAsync(OwnerId owner, IReadOnlyList<Budget.Domain.Accounts.Account>? saves = null, IReadOnlyList<BudgetJournal.JournalEntry>? appends = null)
    {
        await using var scope = fixture.ScopeFor(owner);
        var ledger = scope.ServiceProvider.GetRequiredService<ILedger>();
        var version = await ledger.GetVersionAsync(BudgetLedger.Name, Cancellation);
        (await ledger.CommitAsync(new LedgerCommit(BudgetLedger.Name, version, saves: saves ?? [], appends: appends ?? []), Cancellation)).IsSuccess.ShouldBeTrue();
    }

    private async Task<BsonDocument> RawAsync(string collection, Guid id) =>
        await fixture.Raw(collection).Find(new BsonDocument("_id", new BsonBinaryData(id, GuidRepresentation.Standard))).SingleAsync(Cancellation);
}
