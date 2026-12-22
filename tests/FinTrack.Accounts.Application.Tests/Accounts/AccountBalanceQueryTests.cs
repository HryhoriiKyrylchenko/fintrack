using FinTrack.Accounts.Application.Accounts;
using FinTrack.Accounts.Application.Journal;
using FinTrack.Accounts.Application.Tests.Histories;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Accounts.Domain;
using FinTrack.Shared.Kernel.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;
using FluentResults;

namespace FinTrack.Accounts.Application.Tests.Accounts;

/// <summary>
/// The two new read queries of Accounts (plan 2 C22, step 16): an account's balance history, newest first with the reversal that cancelled
/// each observation, and every account's balance as of a day, as known today.
/// </summary>
public class AccountBalanceQueryTests
{
    private static readonly DateOnly Today = new(2026, 1, 15);

    private readonly CallLog log = new();
    private readonly InMemoryAccounts accounts = new();
    private readonly FakeOwnerSettingsSender settings = new();
    private readonly FakeClock clock = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheHistory_ListsTheObservationsNewestFirst_ByDayThenAsRecorded()
    {
        var bank = await Account("Main bank");
        var first = await Record(bank, 100m, Today.AddDays(-5));
        var third = await Record(bank, 300m, Today.AddDays(-1));
        var second = await Record(bank, 200m, Today.AddDays(-5));

        var history = await History(bank);

        history.Select(observation => observation.Id).ShouldBe([third, second, first]);
        history.Select(observation => observation.Balance.Amount).ShouldBe([300m, 200m, 100m]);
    }

    [Fact]
    public async Task TheHistory_ShowsEveryField_AndWhichReversalCancelledAnObservation()
    {
        var bank = await Account("Main bank");
        var kept = await Record(bank, 100m, Today.AddDays(-2), "Statement", ["bank"]);
        var reversed = await Record(bank, 0m, Today.AddDays(-1));
        var reversal = Guid.CreateVersion7();
        (await Send(new ReverseBalanceObservation(reversal, reversed, Today, null, []))).IsSuccess.ShouldBeTrue();

        var history = await History(bank);

        history.Count.ShouldBe(2);
        history[0].ReversedBy.ShouldBe(reversal);
        var stored = accounts.Journal.Single(entry => entry.Id == kept);
        history[1].Tags.ShouldBe(["bank"]);
        history[1].ShouldBe(new BalanceObservationDto(
            kept, Today.AddDays(-2), Money.From(100m, Currency.Pln), stored.RecordedAt, "Statement", history[1].Tags, null, EntrySource.Manual.Value, null, null));
    }

    [Fact]
    public async Task TheHistory_HoldsOnlyTheAccountsOwnObservations_AndIsEmptyWithoutAny()
    {
        var bank = await Account("Main bank");
        var wallet = await Account("Wallet");
        var group = Guid.CreateVersion7();
        var mine = Guid.CreateVersion7();
        (await Send(new RecordAccountBalances(group, Today, null, [],
            [new(mine, bank, Money.From(5m, Currency.Pln)), new(Guid.CreateVersion7(), wallet, Money.From(7m, Currency.Pln))]))).IsSuccess.ShouldBeTrue();

        (await History(bank)).ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            observation => observation.Id.ShouldBe(mine),
            observation => observation.GroupId.ShouldBe(group));
        (await History(await Account("Savings"))).ShouldBeEmpty();
    }

    [Fact]
    public async Task TheHistoryOfAnUnknownAccount_IsNotFound()
    {
        var result = await new GetAccountBalanceHistoryHandler(new AccountsStateLoader(accounts, accounts))
            .Handle(new GetAccountBalanceHistory(Guid.CreateVersion7()), Cancellation);

        result.ShouldFailWith(AccountsErrorCodes.AccountNotFound, ErrorKind.NotFound);
    }

    [Fact]
    public async Task TheHistoryOfAnArchivedAccount_IsStillShown()
    {
        var bank = await Account("Main bank");
        await Record(bank, 0m, Today);
        (await Send(new ArchiveAccount(bank))).IsSuccess.ShouldBeTrue();

        (await History(bank)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task BalancesOn_GiveEachAccountItsLatestBalanceOnOrBeforeTheDay_ArchivedOnesIncluded()
    {
        var bank = StoredAccount("Main bank", Currency.Pln, createdAt: 1);
        var wallet = StoredAccount("Wallet", Currency.Eur, createdAt: 2);
        var old = StoredAccount("Old savings", Currency.Pln, createdAt: 0, status: Domain.Accounts.AccountStatus.Archived);
        var store = new FakeAccountsStore(log);
        store.Accounts.AddRange([wallet, bank, old]);
        store.Journal.Add(Observation(bank, 100m, Today.AddDays(-10)));
        store.Journal.Add(Observation(bank, 250m, Today.AddDays(-3)));
        store.Journal.Add(Observation(old, 0m, Today.AddDays(-20)));
        var loader = new AccountsStateLoader(new FakeLedger(log), store);

        var on = (await new GetAccountBalancesOnHandler(loader).Handle(new GetAccountBalancesOn(Today.AddDays(-5)), Cancellation)).Value;

        on.ShouldBe(
        [
            new AccountBalanceOnDto(old.Id, "Old savings", Currency.Pln, AccountKind.Bank, AccountStatus.Archived, Money.From(0m, Currency.Pln), Today.AddDays(-20)),
            new AccountBalanceOnDto(bank.Id, "Main bank", Currency.Pln, AccountKind.Bank, AccountStatus.Active, Money.From(100m, Currency.Pln), Today.AddDays(-10)),
            new AccountBalanceOnDto(wallet.Id, "Wallet", Currency.Eur, AccountKind.Bank, AccountStatus.Active, null, null),
        ]);
        log.Calls.ShouldBe(["version", "accounts", "journal", "version"]);
    }

    [Fact]
    public async Task BalancesOn_ADayBeforeEveryObservation_HaveNoBalance_AndADayAfterToday_TheLatest()
    {
        var bank = await Account("Main bank");
        await Record(bank, 40m, Today.AddDays(-2));

        (await BalancesOn(Today.AddDays(-3))).ShouldHaveSingleItem().Balance.ShouldBeNull();
        (await BalancesOn(Today.AddDays(30))).ShouldHaveSingleItem().Balance.ShouldBe(Money.From(40m, Currency.Pln));
    }

    [Fact]
    public async Task BalancesOn_ApplyEveryReversal_WhateverItsDate()
    {
        var bank = await Account("Main bank");
        await Record(bank, 40m, Today.AddDays(-4));
        var reversed = await Record(bank, 70m, Today.AddDays(-2));
        (await Send(new ReverseBalanceObservation(Guid.CreateVersion7(), reversed, Today, null, []))).IsSuccess.ShouldBeTrue();

        // Reversed today, but as known today the 70 was never there, also on a day before the reversal.
        (await BalancesOn(Today.AddDays(-1))).ShouldHaveSingleItem().Balance.ShouldBe(Money.From(40m, Currency.Pln));
    }

    [Fact]
    public async Task BalancesOn_NeedNoSettings()
    {
        var bank = await Account("Main bank");
        await Record(bank, 40m, Today);
        settings.Settings = null;

        (await BalancesOn(Today)).ShouldHaveSingleItem().Balance.ShouldBe(Money.From(40m, Currency.Pln));
    }

    private static Domain.Accounts.Account StoredAccount(string name, Currency currency, int createdAt, Domain.Accounts.AccountStatus status = Domain.Accounts.AccountStatus.Active)
    {
        var account = StoredAccounts.Of(Guid.CreateVersion7(), name, currency, status: status);
        var constructor = typeof(Domain.Accounts.Account).GetConstructors(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Single();
        var created = FakeClock.DefaultStart.AddMinutes(createdAt);
        return (Domain.Accounts.Account)constructor.Invoke(
            [account.Id, account.OwnerId, account.SchemaVersion, account.Version, created, created, account.Name, account.Currency, account.Kind, account.Status, account.Purpose]);
    }

    private static Domain.Journal.BalanceObserved Observation(Domain.Accounts.Account account, decimal balance, DateOnly on) =>
        Domain.Journal.BalanceObserved.Create(
                JournalEntryId.From(Guid.CreateVersion7()),
                FakeOwnerContext.Owner,
                StoredAccounts.Of(account.Id, account.Name, account.Currency),
                Money.From(balance, account.Currency),
                on,
                Today,
                new EntryInfo(null, [], EntrySource.Manual),
                FakeClock.DefaultStart)
            .Value;

    private async Task<IReadOnlyList<BalanceObservationDto>> History(Guid account) =>
        (await new GetAccountBalanceHistoryHandler(new AccountsStateLoader(accounts, accounts)).Handle(new GetAccountBalanceHistory(account), Cancellation)).Value;

    private async Task<IReadOnlyList<AccountBalanceOnDto>> BalancesOn(DateOnly day) =>
        (await new GetAccountBalancesOnHandler(new AccountsStateLoader(accounts, accounts)).Handle(new GetAccountBalancesOn(day), Cancellation)).Value;

    private async Task<Guid> Account(string name)
    {
        var id = Guid.CreateVersion7();
        (await Send(new CreateAccount(id, name, Currency.Pln, AccountKind.Bank))).IsSuccess.ShouldBeTrue();
        return id;
    }

    private async Task<Guid> Record(Guid account, decimal balance, DateOnly on, string? note = null, IReadOnlyList<string>? tags = null)
    {
        var id = Guid.CreateVersion7();
        (await Send(new RecordAccountBalances(null, on, note, tags ?? [], [new AccountBalanceLine(id, account, Money.From(balance, Currency.Pln))])))
            .IsSuccess.ShouldBeTrue();
        clock.Advance(TimeSpan.FromSeconds(1));
        return id;
    }

    private async Task<Result> Send(object command)
    {
        var loader = new AccountsStateLoader(accounts, accounts);
        var owner = new FakeOwnerContext();
        var writer = new AccountsJournalWriter(loader, accounts, owner, clock, settings);
        return command switch
        {
            CreateAccount create => await new CreateAccountHandler(loader, accounts, owner).Handle(create, Cancellation),
            ArchiveAccount archive => await new ArchiveAccountHandler(loader, accounts, settings, clock).Handle(archive, Cancellation),
            RecordAccountBalances balances => await new RecordAccountBalancesHandler(writer).Handle(balances, Cancellation),
            ReverseBalanceObservation reverse => await new ReverseBalanceObservationHandler(writer).Handle(reverse, Cancellation),
            _ => throw new InvalidOperationException($"Unknown command {command.GetType().Name}."),
        };
    }
}
