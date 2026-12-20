// Covers the account parts of FinTrack.Budget.Infrastructure.IntegrationTests.OwnerIsolationTests; step 17 removes those parts there.
using FinTrack.Accounts.Application;
using FinTrack.Accounts.Application.Accounts;
using FinTrack.Accounts.Application.Journal;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Accounts.Domain;
using FinTrack.Budget.Application.Settings;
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

namespace FinTrack.Accounts.Infrastructure.IntegrationTests;

/// <summary>
/// Invariant 12 through every Accounts handler (plan 2 step 16): owner B never sees owner A's accounts or balances, and nothing B does,
/// even with A's IDs, changes anything of A's. A's stored documents and ledger version are compared byte for byte before and after.
/// </summary>
public sealed class OwnerIsolationTests(AccountsFixture fixture)
{
    // The fixture's clock is FakeClock.DefaultStart: 2026-01-15 in Warsaw.
    private static readonly DateOnly Today = new(2026, 1, 15);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnotherOwner_NeverSeesOrChangesAnything_ThroughAnyHandler()
    {
        // Owner A: two accounts, balances, a reversal.
        var a = AccountsFixture.NewOwner();
        await SettingsAsync(a);
        var bank = Guid.CreateVersion7();
        var wallet = Guid.CreateVersion7();
        (await SendAsync<CreateAccountHandler, CreateAccount>(a, new CreateAccount(bank, "Main bank", Currency.Pln, AccountKind.Bank))).IsSuccess.ShouldBeTrue();
        (await SendAsync<CreateAccountHandler, CreateAccount>(a, new CreateAccount(wallet, "Wallet", Currency.Pln, AccountKind.Cash))).IsSuccess.ShouldBeTrue();
        var kept = Guid.CreateVersion7();
        var reversed = Guid.CreateVersion7();
        (await SendAsync<RecordAccountBalancesHandler, RecordAccountBalances>(a, new RecordAccountBalances(Guid.CreateVersion7(), Today.AddDays(-1), null, [],
            [new(kept, bank, Pln(800m)), new(reversed, wallet, Pln(0m))]))).IsSuccess.ShouldBeTrue();
        var reversal = Guid.CreateVersion7();
        (await SendAsync<ReverseBalanceObservationHandler, ReverseBalanceObservation>(a, new ReverseBalanceObservation(reversal, reversed, Today, null, []))).IsSuccess.ShouldBeTrue();
        var before = await RawAsync(a);

        // Owner B reads: nothing of A's.
        var b = AccountsFixture.NewOwner();
        await SettingsAsync(b);
        (await QueryAsync<GetAccountsHandler, GetAccounts, IReadOnlyList<AccountDto>>(b, new GetAccounts(IncludeArchived: true))).Value.ShouldBeEmpty();
        (await QueryAsync<GetAccountBalancesOnHandler, GetAccountBalancesOn, IReadOnlyList<AccountBalanceOnDto>>(b, new GetAccountBalancesOn(Today))).Value.ShouldBeEmpty();
        (await QueryAsync<GetAccountBalanceHistoryHandler, GetAccountBalanceHistory, IReadOnlyList<BalanceObservationDto>>(b, new GetAccountBalanceHistory(bank)))
            .ShouldFailWith(AccountsErrorCodes.AccountNotFound, ErrorKind.NotFound);

        // Owner B writes with A's IDs: A's accounts are not found, A's entries are not found, and A's IDs are taken (the unique _id).
        (await SendAsync<RenameAccountHandler, RenameAccount>(b, new RenameAccount(bank, "Stolen"))).ShouldFailWith(AccountsErrorCodes.AccountNotFound, ErrorKind.NotFound);
        (await SendAsync<ArchiveAccountHandler, ArchiveAccount>(b, new ArchiveAccount(wallet))).ShouldFailWith(AccountsErrorCodes.AccountNotFound, ErrorKind.NotFound);
        (await SendAsync<UnarchiveAccountHandler, UnarchiveAccount>(b, new UnarchiveAccount(wallet))).ShouldFailWith(AccountsErrorCodes.AccountNotFound, ErrorKind.NotFound);
        (await SendAsync<RecordAccountBalancesHandler, RecordAccountBalances>(b, new RecordAccountBalances(null, Today, null, [], [new(Guid.CreateVersion7(), bank, Pln(1m))])))
            .ShouldFailWith(AccountsErrorCodes.AccountNotFound, ErrorKind.NotFound);
        (await SendAsync<ReverseBalanceObservationHandler, ReverseBalanceObservation>(b, new ReverseBalanceObservation(Guid.CreateVersion7(), kept, Today, null, [])))
            .ShouldFailWith(AccountsErrorCodes.EntryNotFound, ErrorKind.NotFound);
        (await SendAsync<CreateAccountHandler, CreateAccount>(b, new CreateAccount(bank, "Main bank", Currency.Pln, AccountKind.Bank))).IsFailed.ShouldBeTrue();
        var own = Guid.CreateVersion7();
        (await SendAsync<CreateAccountHandler, CreateAccount>(b, new CreateAccount(own, "Main bank", Currency.Pln, AccountKind.Bank))).IsSuccess.ShouldBeTrue();
        (await SendAsync<RecordAccountBalancesHandler, RecordAccountBalances>(b, new RecordAccountBalances(null, Today, null, [], [new(kept, own, Pln(1m))]))).IsFailed.ShouldBeTrue();
        (await SendAsync<ReverseBalanceObservationHandler, ReverseBalanceObservation>(b, new ReverseBalanceObservation(reversal, kept, Today, null, []))).IsFailed.ShouldBeTrue();

        // A is unchanged, byte for byte, and B holds only its own account.
        (await RawAsync(a)).ShouldBe(before);
        (await QueryAsync<GetAccountsHandler, GetAccounts, IReadOnlyList<AccountDto>>(b, new GetAccounts())).Value.ShouldHaveSingleItem().Id.ShouldBe(own);
    }

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    // The owner's Accounts ledger version and every document of the owner in the Accounts collections, as their bytes.
    private async Task<string> RawAsync(OwnerId owner)
    {
        var filter = new BsonDocument("ownerId", new BsonBinaryData(owner.Value, GuidRepresentation.Standard));
        var accounts = await fixture.Raw(AccountsCollections.Accounts).Find(filter).SortBy(document => document["_id"]).ToListAsync(Cancellation);
        var journal = await fixture.Raw(AccountsCollections.Journal).Find(filter).SortBy(document => document["_id"]).ToListAsync(Cancellation);
        await using var scope = fixture.ScopeFor(owner);
        var version = await scope.ServiceProvider.GetRequiredService<ILedger>().GetVersionAsync(AccountsLedger.Name, Cancellation);
        return string.Join('\n', [version.ToString(System.Globalization.CultureInfo.InvariantCulture), .. accounts.Concat(journal).Select(document => Convert.ToHexString(document.ToBson()))]);
    }

    private async Task SettingsAsync(OwnerId owner)
    {
        await using var scope = fixture.ScopeFor(owner);
        (await ActivatorUtilities.CreateInstance<SaveOwnerSettingsHandler>(scope.ServiceProvider).Handle(new SaveOwnerSettings(Currency.Pln, "Europe/Warsaw", "pl-PL"), Cancellation))
            .IsSuccess.ShouldBeTrue();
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
}
