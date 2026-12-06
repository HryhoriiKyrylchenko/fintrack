using FinTrack.Budget.Application;
using FinTrack.Budget.Application.Accounts;
using FinTrack.Budget.Application.Journal;
using FinTrack.Budget.Application.Settings;
using FinTrack.Budget.Contracts.V1.Accounts;
using FinTrack.Budget.Domain;
using FinTrack.Budget.Domain.Journal;
using FinTrack.Shared.Kernel.Ids;
using FinTrack.Shared.Kernel.Ledger;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;
using FluentResults;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using JournalEntryType = FinTrack.Budget.Contracts.V1.Journal.JournalEntryType;

namespace FinTrack.Budget.Infrastructure.IntegrationTests.Accounts;

/// <summary>
/// An account's life through the real handlers, ledger and MongoDB (plan 2 step 3): created, balances recorded and reversed, renamed,
/// archived and unarchived, then everything read back from the store and replayed; and an owner's documents of phases 1a and 1b,
/// written before accounts existed, still read.
/// </summary>
public sealed class AccountLifeCycleTests(BudgetFixture fixture)
{
    // The fixture's clock is FakeClock.DefaultStart: 2026-01-15 in Warsaw.
    private static readonly DateOnly Today = new(2026, 1, 15);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnAccountsLife_IsStored_AndReplayedFromTheStore()
    {
        var owner = BudgetFixture.NewOwner();
        (await SendAsync<SaveOwnerSettingsHandler, SaveOwnerSettings>(owner, new SaveOwnerSettings(Currency.Pln, "Europe/Warsaw", "pl-PL"))).IsSuccess.ShouldBeTrue();
        var bank = Guid.CreateVersion7();
        var wallet = Guid.CreateVersion7();
        (await SendAsync<CreateAccountHandler, CreateAccount>(owner, new CreateAccount(bank, "Main bank", Currency.Pln, AccountKind.Bank))).IsSuccess.ShouldBeTrue();
        (await SendAsync<CreateAccountHandler, CreateAccount>(owner, new CreateAccount(wallet, "Wallet", Currency.Eur, AccountKind.Cash))).IsSuccess.ShouldBeTrue();

        var group = Guid.CreateVersion7();
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();
        var balances = new RecordAccountBalances(group, Today.AddDays(-2), "Month end", ["review"],
            [new(first, bank, Money.From(1500m, Currency.Pln)), new(second, wallet, Money.From(35.5m, Currency.Eur))]);
        (await SendAsync<RecordAccountBalancesHandler, RecordAccountBalances>(owner, balances)).IsSuccess.ShouldBeTrue();
        (await SendAsync<RecordAccountBalancesHandler, RecordAccountBalances>(owner, balances)).IsSuccess.ShouldBeTrue();
        (await VersionAsync(owner)).ShouldBe(4);

        (await SendAsync<ArchiveAccountHandler, ArchiveAccount>(owner, new ArchiveAccount(wallet))).ShouldFailWith(BudgetErrorCodes.AccountNotEmpty, ErrorKind.BusinessRule);
        var zero = Guid.CreateVersion7();
        (await SendAsync<RecordAccountBalancesHandler, RecordAccountBalances>(owner, new RecordAccountBalances(null, Today, null, [], [new(zero, wallet, Money.From(0m, Currency.Eur))])))
            .IsSuccess.ShouldBeTrue();
        (await SendAsync<ArchiveAccountHandler, ArchiveAccount>(owner, new ArchiveAccount(wallet))).IsSuccess.ShouldBeTrue();
        (await SendAsync<RecordAccountBalancesHandler, RecordAccountBalances>(owner, new RecordAccountBalances(null, Today, null, [], [new(Guid.CreateVersion7(), wallet, Money.From(1m, Currency.Eur))])))
            .ShouldFailWith(BudgetErrorCodes.AccountArchived, ErrorKind.BusinessRule);
        (await SendAsync<ReverseEntryHandler, ReverseEntry>(owner, new ReverseEntry(Guid.CreateVersion7(), zero, Today, null, [])))
            .ShouldFailWith(BudgetErrorCodes.AccountArchived, ErrorKind.BusinessRule);
        (await SendAsync<RenameAccountHandler, RenameAccount>(owner, new RenameAccount(bank, "Current account"))).IsSuccess.ShouldBeTrue();
        var reversal = Guid.CreateVersion7();
        (await SendAsync<ReverseEntryHandler, ReverseEntry>(owner, new ReverseEntry(reversal, first, Today, null, []))).IsSuccess.ShouldBeTrue();
        (await SendAsync<UnarchiveAccountHandler, UnarchiveAccount>(owner, new UnarchiveAccount(wallet))).IsSuccess.ShouldBeTrue();

        // Read back from the store and replayed.
        var all = (await QueryAsync<GetAccountsHandler, GetAccounts, IReadOnlyList<AccountDto>>(owner, new GetAccounts(IncludeArchived: true))).Value;
        all.ShouldBe(
        [
            new AccountDto(bank, "Current account", Currency.Pln, AccountKind.Bank, AccountStatus.Active, null, null),
            new AccountDto(wallet, "Wallet", Currency.Eur, AccountKind.Cash, AccountStatus.Active, Money.From(0m, Currency.Eur), Today),
        ], ignoreOrder: true);
        var state = await StateAsync(owner);

        // One commit's entries share their date and time, so the replay orders them by ID.
        state.Journal.OfType<BalanceObserved>().Select(observed => observed.Id).ShouldBe([first, second, zero], ignoreOrder: true);
        state.StateAsOf(Today).AccountBalanceOn(Domain.Accounts.AccountId.From(wallet), Today.AddDays(-1))!.Balance.ShouldBe(Money.From(35.50m, Currency.Eur));
        state.StateAsOf(Today).Balances.ShouldBeEmpty();
        (await RawAccountAsync(bank))["version"].ShouldBe(new BsonInt64(2));
        (await RawAccountAsync(wallet))["version"].ShouldBe(new BsonInt64(3));

        // The journal shows each observation with its account and balance, and its reversal.
        var journal = (await QueryAsync<GetJournalHandler, Contracts.V1.Journal.GetJournal, Contracts.V1.Journal.JournalPageDto>(owner, new Contracts.V1.Journal.GetJournal())).Value;
        var dto = journal.Entries.Single(entry => entry.Id == first);
        (dto.Type, dto.AccountId, dto.Amount, dto.GroupId, dto.ReversedBy).ShouldBe((JournalEntryType.BalanceObserved, (Guid?)bank, (Money?)Money.From(1500m, Currency.Pln), (Guid?)group, (Guid?)reversal));
    }

    [Fact]
    public async Task DocumentsWrittenBeforeAccountsExisted_StillRead_WithNoAccounts()
    {
        // An owner of phases 1a and 1b, written by hand as stored then: settings, a bucket, a deposit, a limit; no account.
        var owner = BudgetFixture.NewOwner();
        var bucket = Guid.CreateVersion7();
        var ownerId = Uuid(owner.Value);
        var instant = new BsonDateTime(FakeClock.DefaultStart.UtcDateTime);
        await fixture.Raw(BudgetCollections.Settings).InsertOneAsync(new BsonDocument
        {
            { "_id", Uuid(Guid.CreateVersion7()) }, { "ownerId", ownerId }, { "schemaVersion", 1 }, { "version", 1L }, { "createdAt", instant }, { "updatedAt", instant },
            { "reportingCurrency", "PLN" }, { "timeZone", "Europe/Warsaw" }, { "locale", "pl-PL" },
        }, cancellationToken: Cancellation);
        await fixture.Raw(BudgetCollections.Buckets).InsertOneAsync(new BsonDocument
        {
            { "_id", Uuid(bucket) }, { "ownerId", ownerId }, { "schemaVersion", 1 }, { "version", 1L }, { "createdAt", instant }, { "updatedAt", instant },
            { "name", "Cushion" }, { "currency", "PLN" }, { "kind", "Savings" }, { "status", "Active" }, { "systemRole", "None" },
        }, cancellationToken: Cancellation);
        await fixture.Raw(BudgetCollections.Journal).InsertManyAsync(
        [
            new BsonDocument
            {
                { "_id", Uuid(Guid.CreateVersion7()) }, { "type", "Deposit" }, { "ownerId", ownerId }, { "schemaVersion", 1 }, { "recordedAt", instant },
                { "occurredOn", "2026-01-10" }, { "tags", new BsonArray() }, { "source", "Manual" }, { "bucketId", Uuid(bucket) },
                { "amount", new BsonDocument { { "amount", new BsonDecimal128(120.00m) }, { "currency", "PLN" } } },
            },
            new BsonDocument
            {
                { "_id", Uuid(Guid.CreateVersion7()) }, { "type", "LimitChanged" }, { "ownerId", ownerId }, { "schemaVersion", 1 }, { "recordedAt", instant },
                { "occurredOn", "2026-01-11" }, { "tags", new BsonArray() }, { "source", "Manual" }, { "bucketId", Uuid(bucket) },
                { "limit", new BsonDocument { { "amount", new BsonDecimal128(500.00m) }, { "currency", "PLN" } } },
            },
        ], cancellationToken: Cancellation);

        var state = await StateAsync(owner);

        state.Accounts.ShouldBeEmpty();
        state.Buckets.ShouldHaveSingleItem().Id.ShouldBe(bucket);
        state.StateAsOf(Today).BalanceOf(Domain.Buckets.BucketId.From(bucket)).Available.ShouldBe(Money.From(120m, Currency.Pln));
        (await QueryAsync<GetAccountsHandler, GetAccounts, IReadOnlyList<AccountDto>>(owner, new GetAccounts(IncludeArchived: true))).Value.ShouldBeEmpty();
    }

    private async Task<Result> SendAsync<THandler, TCommand>(OwnerId owner, TCommand command)
        where THandler : ICommandHandler<TCommand, Result>
        where TCommand : ICommand<Result>
    {
        await using var scope = fixture.ScopeFor(owner);
        return await ActivatorUtilities.CreateInstance<THandler>(scope.ServiceProvider).Handle(command, Cancellation);
    }

    private async Task<Result<TValue>> QueryAsync<THandler, TQuery, TValue>(OwnerId owner, TQuery query)
        where THandler : IQueryHandler<TQuery, Result<TValue>>
        where TQuery : IQuery<Result<TValue>>
    {
        await using var scope = fixture.ScopeFor(owner);
        return await ActivatorUtilities.CreateInstance<THandler>(scope.ServiceProvider).Handle(query, Cancellation);
    }

    private async Task<BudgetSnapshot> StateAsync(OwnerId owner)
    {
        await using var scope = fixture.ScopeFor(owner);
        return (await scope.ServiceProvider.GetRequiredService<BudgetStateLoader>().LoadAsync(Cancellation)).Value;
    }

    private async Task<long> VersionAsync(OwnerId owner)
    {
        await using var scope = fixture.ScopeFor(owner);
        return await scope.ServiceProvider.GetRequiredService<ILedger>().GetVersionAsync(BudgetLedger.Name, Cancellation);
    }

    private async Task<BsonDocument> RawAccountAsync(Guid id) =>
        await fixture.Raw(BudgetCollections.Accounts).Find(new BsonDocument("_id", Uuid(id))).SingleAsync(Cancellation);

    private static BsonBinaryData Uuid(Guid value) => new(value, GuidRepresentation.Standard);
}
