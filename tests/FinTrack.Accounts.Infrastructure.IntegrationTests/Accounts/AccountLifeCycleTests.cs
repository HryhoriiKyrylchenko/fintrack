// Copy of FinTrack.Budget.Infrastructure.IntegrationTests.Accounts.AccountLifeCycleTests (its first test); step 17 deletes the Budget original, its Budget-only second test included.
using FinTrack.Accounts.Application;
using FinTrack.Accounts.Application.Accounts;
using FinTrack.Accounts.Application.Journal;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Accounts.Domain;
using FinTrack.Accounts.Domain.Journal;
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

namespace FinTrack.Accounts.Infrastructure.IntegrationTests.Accounts;

/// <summary>
/// An account's life through the real Accounts handlers, ledger and MongoDB (plan 2 step 3, moved to Accounts in step 16): created,
/// balances recorded and reversed, renamed, archived and unarchived, then everything read back from the store and replayed, with "today"
/// from Budget's settings.
/// </summary>
public sealed class AccountLifeCycleTests(AccountsFixture fixture)
{
    // The fixture's clock is FakeClock.DefaultStart: 2026-01-15 in Warsaw.
    private static readonly DateOnly Today = new(2026, 1, 15);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnAccountsLife_IsStored_AndReplayedFromTheStore()
    {
        var owner = AccountsFixture.NewOwner();
        await SettingsAsync(owner);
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
        (await VersionAsync(owner)).ShouldBe(3);

        (await SendAsync<ArchiveAccountHandler, ArchiveAccount>(owner, new ArchiveAccount(wallet))).ShouldFailWith(AccountsErrorCodes.AccountNotEmpty, ErrorKind.BusinessRule);
        var zero = Guid.CreateVersion7();
        (await SendAsync<RecordAccountBalancesHandler, RecordAccountBalances>(owner, new RecordAccountBalances(null, Today, null, [], [new(zero, wallet, Money.From(0m, Currency.Eur))])))
            .IsSuccess.ShouldBeTrue();
        (await SendAsync<ArchiveAccountHandler, ArchiveAccount>(owner, new ArchiveAccount(wallet))).IsSuccess.ShouldBeTrue();
        (await SendAsync<RecordAccountBalancesHandler, RecordAccountBalances>(owner, new RecordAccountBalances(null, Today, null, [], [new(Guid.CreateVersion7(), wallet, Money.From(1m, Currency.Eur))])))
            .ShouldFailWith(AccountsErrorCodes.AccountArchived, ErrorKind.BusinessRule);
        (await SendAsync<ReverseBalanceObservationHandler, ReverseBalanceObservation>(owner, new ReverseBalanceObservation(Guid.CreateVersion7(), zero, Today, null, [])))
            .ShouldFailWith(AccountsErrorCodes.AccountArchived, ErrorKind.BusinessRule);
        (await SendAsync<RenameAccountHandler, RenameAccount>(owner, new RenameAccount(bank, "Current account"))).IsSuccess.ShouldBeTrue();
        var reversal = Guid.CreateVersion7();
        (await SendAsync<ReverseBalanceObservationHandler, ReverseBalanceObservation>(owner, new ReverseBalanceObservation(reversal, first, Today, null, []))).IsSuccess.ShouldBeTrue();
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
        state.State.AccountBalanceOn(Domain.Accounts.AccountId.From(wallet), Today.AddDays(-1))!.Balance.ShouldBe(Money.From(35.50m, Currency.Eur));
        (await RawAccountAsync(bank))["version"].ShouldBe(new BsonInt64(2));
        (await RawAccountAsync(wallet))["version"].ShouldBe(new BsonInt64(3));

        // The history shows each observation with its balance, and its reversal; the balances on a day follow it.
        var history = (await QueryAsync<GetAccountBalanceHistoryHandler, GetAccountBalanceHistory, IReadOnlyList<BalanceObservationDto>>(owner, new GetAccountBalanceHistory(bank))).Value;
        var dto = history.ShouldHaveSingleItem();
        (dto.Id, dto.Balance, dto.GroupId, dto.Note, dto.ReversedBy).ShouldBe((first, Money.From(1500m, Currency.Pln), (Guid?)group, "Month end", (Guid?)reversal));
        var on = (await QueryAsync<GetAccountBalancesOnHandler, GetAccountBalancesOn, IReadOnlyList<AccountBalanceOnDto>>(owner, new GetAccountBalancesOn(Today.AddDays(-1)))).Value;
        on.Single(account => account.AccountId == bank).Balance.ShouldBeNull();
        on.Single(account => account.AccountId == wallet).Balance.ShouldBe(Money.From(35.5m, Currency.Eur));
    }

    [Fact]
    public async Task WithoutBudgetSettings_TheAccountsCommandsThatNeedToday_AreSettingsNotFound()
    {
        var owner = AccountsFixture.NewOwner();
        var bank = Guid.CreateVersion7();
        (await SendAsync<CreateAccountHandler, CreateAccount>(owner, new CreateAccount(bank, "Main bank", Currency.Pln, AccountKind.Bank))).IsSuccess.ShouldBeTrue();

        (await SendAsync<RecordAccountBalancesHandler, RecordAccountBalances>(owner, new RecordAccountBalances(null, Today, null, [], [new(Guid.CreateVersion7(), bank, Money.From(1m, Currency.Pln))])))
            .ShouldFailWith(AccountsErrorCodes.SettingsNotFound, ErrorKind.NotFound);
        (await SendAsync<ArchiveAccountHandler, ArchiveAccount>(owner, new ArchiveAccount(bank))).ShouldFailWith(AccountsErrorCodes.SettingsNotFound, ErrorKind.NotFound);
        (await QueryAsync<GetAccountsHandler, GetAccounts, IReadOnlyList<AccountDto>>(owner, new GetAccounts())).Value.ShouldHaveSingleItem().LatestBalance.ShouldBeNull();
    }

    [Fact]
    public async Task TodayComesFromTheOwnersTimeZone_InBudgetsSettings()
    {
        // At 2026-01-15 09:30 UTC it is still the 14th in Honolulu (UTC-10), so a balance of the 15th is in the future there.
        var owner = AccountsFixture.NewOwner();
        await SettingsAsync(owner, "Pacific/Honolulu");
        var bank = Guid.CreateVersion7();
        (await SendAsync<CreateAccountHandler, CreateAccount>(owner, new CreateAccount(bank, "Main bank", Currency.Pln, AccountKind.Bank))).IsSuccess.ShouldBeTrue();

        (await SendAsync<RecordAccountBalancesHandler, RecordAccountBalances>(owner, new RecordAccountBalances(null, Today, null, [], [new(Guid.CreateVersion7(), bank, Money.From(1m, Currency.Pln))])))
            .ShouldFailWith(AccountsErrorCodes.EntryDateInFuture, ErrorKind.BusinessRule);
        (await SendAsync<RecordAccountBalancesHandler, RecordAccountBalances>(owner, new RecordAccountBalances(null, Today.AddDays(-1), null, [], [new(Guid.CreateVersion7(), bank, Money.From(1m, Currency.Pln))])))
            .IsSuccess.ShouldBeTrue();
    }

    private async Task SettingsAsync(OwnerId owner, string timeZone = "Europe/Warsaw")
    {
        await using var scope = fixture.ScopeFor(owner);
        (await ActivatorUtilities.CreateInstance<SaveOwnerSettingsHandler>(scope.ServiceProvider).Handle(new SaveOwnerSettings(Currency.Pln, timeZone, "pl-PL"), Cancellation))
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

    private async Task<AccountsSnapshot> StateAsync(OwnerId owner)
    {
        await using var scope = fixture.ScopeFor(owner);
        return (await scope.ServiceProvider.GetRequiredService<AccountsStateLoader>().LoadAsync(Cancellation)).Value;
    }

    private async Task<long> VersionAsync(OwnerId owner)
    {
        await using var scope = fixture.ScopeFor(owner);
        return await scope.ServiceProvider.GetRequiredService<ILedger>().GetVersionAsync(AccountsLedger.Name, Cancellation);
    }

    private async Task<BsonDocument> RawAccountAsync(Guid id) =>
        await fixture.Raw(AccountsCollections.Accounts).Find(new BsonDocument("_id", Uuid(id))).SingleAsync(Cancellation);

    private static BsonBinaryData Uuid(Guid value) => new(value, GuidRepresentation.Standard);
}
