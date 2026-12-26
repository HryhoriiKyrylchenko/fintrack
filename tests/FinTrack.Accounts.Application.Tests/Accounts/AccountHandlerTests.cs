using FinTrack.Accounts.Application.Accounts;
using FinTrack.Accounts.Application.Journal;
using FinTrack.Accounts.Application.Tests.Histories;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Accounts.Domain;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;
using FluentResults;
using DomainAccount = FinTrack.Accounts.Domain.Accounts.Account;
using DomainKind = FinTrack.Accounts.Domain.Accounts.AccountKind;
using DomainPurpose = FinTrack.Accounts.Domain.Accounts.AccountPurpose;
using DomainStatus = FinTrack.Accounts.Domain.Accounts.AccountStatus;

namespace FinTrack.Accounts.Application.Tests.Accounts;

/// <summary>
/// Creating, renaming, archiving, unarchiving and listing accounts (plan 2 C2, step 3, moved to Accounts in step 16): one commit per real
/// change under the version read first, nothing written for a repeat (invariant 13), and archiving by the latest recorded balance today,
/// with "today" from Budget's <c>GetOwnerSettings</c>.
/// </summary>
public class AccountHandlerTests
{
    private static readonly DateOnly Today = new(2026, 1, 15);

    private readonly CallLog log = new();
    private readonly FakeLedger ledger;
    private readonly FakeAccountsStore store;
    private readonly InMemoryAccounts accounts = new();
    private readonly FakeOwnerSettingsSender settings = new() { Settings = null };
    private readonly FakeClock clock = new();

    public AccountHandlerTests()
    {
        ledger = new FakeLedger(log);
        store = new FakeAccountsStore(log);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_CommitsANewAccount_UnderTheVersionReadFirst()
    {
        ledger.Version = 5;
        var id = Guid.CreateVersion7();

        var result = await new CreateAccountHandler(new AccountsStateLoader(ledger, store), ledger, new FakeOwnerContext())
            .Handle(new CreateAccount(id, "Main bank", Currency.Pln, AccountKind.Bank), Cancellation);

        result.IsSuccess.ShouldBeTrue();
        log.Calls.ShouldBe(["version", "accounts", "journal", "version", "commit"]);
        var commit = ledger.Commits.ShouldHaveSingleItem();
        commit.Ledger.ShouldBe(AccountsLedger.Name);
        commit.ExpectedVersion.ShouldBe(5);
        commit.Appends.ShouldBeEmpty();
        var account = commit.Saves.ShouldHaveSingleItem().ShouldBeOfType<DomainAccount>();
        (account.Id, account.OwnerId, account.Name, account.Currency, account.Kind, account.Status, account.Version)
            .ShouldBe((id, FakeOwnerContext.Owner, "Main bank", Currency.Pln, DomainKind.Bank, DomainStatus.Active, 0L));
    }

    [Theory]
    [InlineData(AccountKind.Bank, DomainKind.Bank)]
    [InlineData(AccountKind.Cash, DomainKind.Cash)]
    [InlineData(AccountKind.Other, DomainKind.Other)]
    public async Task Create_MapsTheKind(AccountKind kind, DomainKind expected)
    {
        Settings();
        var id = Guid.CreateVersion7();

        (await Send(new CreateAccount(id, "Wallet", Currency.Eur, kind))).IsSuccess.ShouldBeTrue();

        accounts.Accounts.ShouldHaveSingleItem().Kind.ShouldBe(expected);
    }

    [Fact]
    public async Task Create_NeedsNoSettings()
    {
        (await Send(new CreateAccount(Guid.CreateVersion7(), "Wallet", Currency.Pln, AccountKind.Cash))).IsSuccess.ShouldBeTrue();

        accounts.Accounts.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Create_WithAnIdThatIsNotVersion7_IsRefused_BeforeAnythingIsRead()
    {
        var result = await new CreateAccountHandler(new AccountsStateLoader(ledger, store), ledger, new FakeOwnerContext())
            .Handle(new CreateAccount(Guid.NewGuid(), "Wallet", Currency.Pln, AccountKind.Cash), Cancellation);

        result.ShouldFailWith(ErrorCodes.IdInvalid, ErrorKind.Validation);
        log.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Create_RepeatedWithTheSameValues_WritesNothing_AndWithOtherValues_IsIdReused()
    {
        var id = Guid.CreateVersion7();
        await Send(new CreateAccount(id, "Wallet", Currency.Pln, AccountKind.Cash));
        var version = accounts.Version;

        (await Send(new CreateAccount(id, "Wallet", Currency.Pln, AccountKind.Cash))).IsSuccess.ShouldBeTrue();
        (await Send(new CreateAccount(id, "wallet", Currency.Pln, AccountKind.Cash))).ShouldFailWith(AccountsErrorCodes.AccountIdReused, ErrorKind.Conflict);
        (await Send(new CreateAccount(id, "Wallet", Currency.Eur, AccountKind.Cash))).ShouldFailWith(AccountsErrorCodes.AccountIdReused, ErrorKind.Conflict);
        (await Send(new CreateAccount(id, "Wallet", Currency.Pln, AccountKind.Other))).ShouldFailWith(AccountsErrorCodes.AccountIdReused, ErrorKind.Conflict);

        accounts.Version.ShouldBe(version);
    }

    [Fact]
    public async Task Create_RepeatedAfterARename_IsIdReused()
    {
        var id = Guid.CreateVersion7();
        await Send(new CreateAccount(id, "Wallet", Currency.Pln, AccountKind.Cash));
        await Send(new RenameAccount(id, "Purse"));

        (await Send(new CreateAccount(id, "Wallet", Currency.Pln, AccountKind.Cash))).ShouldFailWith(AccountsErrorCodes.AccountIdReused, ErrorKind.Conflict);
    }

    [Fact]
    public async Task Create_WithTheNameOfAnActiveAccount_IsRefused_ButNotWithTheNameOfAnArchivedOne()
    {
        Settings();
        var first = Guid.CreateVersion7();
        await Send(new CreateAccount(first, "Wallet", Currency.Pln, AccountKind.Cash));

        (await Send(new CreateAccount(Guid.CreateVersion7(), "WALLET", Currency.Eur, AccountKind.Cash)))
            .ShouldFailWith(AccountsErrorCodes.AccountNameTaken, ErrorKind.BusinessRule);

        (await Send(new ArchiveAccount(first))).IsSuccess.ShouldBeTrue();
        (await Send(new CreateAccount(Guid.CreateVersion7(), "Wallet", Currency.Eur, AccountKind.Cash))).IsSuccess.ShouldBeTrue();
        accounts.Accounts.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Rename_CommitsTheNewName_AndKeepsEverythingElse()
    {
        var id = Guid.CreateVersion7();
        await Send(new CreateAccount(id, "Wallet", Currency.Pln, AccountKind.Cash));

        (await Send(new RenameAccount(id, "Purse"))).IsSuccess.ShouldBeTrue();

        var account = accounts.Accounts.ShouldHaveSingleItem();
        (account.Name, account.Currency, account.Kind, account.Status, account.Version).ShouldBe(("Purse", Currency.Pln, DomainKind.Cash, DomainStatus.Active, 2L));
    }

    [Fact]
    public async Task Rename_ToTheSameName_WritesNothing_AndACaseOnlyChange_IsARename()
    {
        var id = Guid.CreateVersion7();
        await Send(new CreateAccount(id, "Wallet", Currency.Pln, AccountKind.Cash));
        var version = accounts.Version;

        (await Send(new RenameAccount(id, "Wallet"))).IsSuccess.ShouldBeTrue();
        accounts.Version.ShouldBe(version);

        (await Send(new RenameAccount(id, "wallet"))).IsSuccess.ShouldBeTrue();
        accounts.Accounts.ShouldHaveSingleItem().Name.ShouldBe("wallet");
    }

    [Fact]
    public async Task Rename_OfAnUnknownAccount_IsNotFound_AndToATakenName_IsRefused()
    {
        var id = Guid.CreateVersion7();
        await Send(new CreateAccount(id, "Wallet", Currency.Pln, AccountKind.Cash));
        await Send(new CreateAccount(Guid.CreateVersion7(), "Main bank", Currency.Pln, AccountKind.Bank));

        (await Send(new RenameAccount(Guid.CreateVersion7(), "Purse"))).ShouldFailWith(AccountsErrorCodes.AccountNotFound, ErrorKind.NotFound);
        (await Send(new RenameAccount(id, "main BANK"))).ShouldFailWith(AccountsErrorCodes.AccountNameTaken, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task Rename_OfAnArchivedAccount_IsRefused()
    {
        Settings();
        var id = Guid.CreateVersion7();
        await Send(new CreateAccount(id, "Wallet", Currency.Pln, AccountKind.Cash));
        await Send(new ArchiveAccount(id));

        (await Send(new RenameAccount(id, "Purse"))).ShouldFailWith(AccountsErrorCodes.AccountArchived, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task Create_IsForSavings_UnlessItIsToldOtherwise()
    {
        await Send(new CreateAccount(Guid.CreateVersion7(), "Main bank", Currency.Pln, AccountKind.Bank));
        await Send(new CreateAccount(Guid.CreateVersion7(), "Wallet", Currency.Pln, AccountKind.Cash, AccountPurpose.Spending));

        accounts.Accounts.Select(account => account.Purpose).ShouldBe([DomainPurpose.Savings, DomainPurpose.Spending]);
    }

    [Fact]
    public async Task Create_RepeatedWithAnotherPurpose_IsIdReused_AndWithTheSameOne_WritesNothing()
    {
        var id = Guid.CreateVersion7();
        await Send(new CreateAccount(id, "Wallet", Currency.Pln, AccountKind.Cash, AccountPurpose.Spending));
        var version = accounts.Version;

        (await Send(new CreateAccount(id, "Wallet", Currency.Pln, AccountKind.Cash, AccountPurpose.Spending))).IsSuccess.ShouldBeTrue();
        (await Send(new CreateAccount(id, "Wallet", Currency.Pln, AccountKind.Cash))).ShouldFailWith(AccountsErrorCodes.AccountIdReused, ErrorKind.Conflict);
        accounts.Version.ShouldBe(version);

        var savings = Guid.CreateVersion7();
        await Send(new CreateAccount(savings, "Main bank", Currency.Pln, AccountKind.Bank));
        (await Send(new CreateAccount(savings, "Main bank", Currency.Pln, AccountKind.Bank, AccountPurpose.Spending))).ShouldFailWith(AccountsErrorCodes.AccountIdReused, ErrorKind.Conflict);
    }

    [Fact]
    public async Task SetPurpose_CommitsTheChange_AndKeepsEverythingElse()
    {
        var id = Guid.CreateVersion7();
        await Send(new CreateAccount(id, "Wallet", Currency.Pln, AccountKind.Cash));

        (await Send(new SetAccountPurpose(id, AccountPurpose.Spending))).IsSuccess.ShouldBeTrue();

        var account = accounts.Accounts.ShouldHaveSingleItem();
        (account.Purpose, account.Name, account.Currency, account.Kind, account.Status, account.Version)
            .ShouldBe((DomainPurpose.Spending, "Wallet", Currency.Pln, DomainKind.Cash, DomainStatus.Active, 2L));

        (await Send(new SetAccountPurpose(id, AccountPurpose.Savings))).IsSuccess.ShouldBeTrue();
        accounts.Accounts.ShouldHaveSingleItem().Purpose.ShouldBe(DomainPurpose.Savings);
    }

    [Fact]
    public async Task SetPurpose_ToTheCurrentOne_WritesNothing()
    {
        var id = Guid.CreateVersion7();
        await Send(new CreateAccount(id, "Wallet", Currency.Pln, AccountKind.Cash));
        var version = accounts.Version;

        (await Send(new SetAccountPurpose(id, AccountPurpose.Savings))).IsSuccess.ShouldBeTrue();

        accounts.Version.ShouldBe(version);
    }

    [Fact]
    public async Task SetPurpose_OfAnUnknownAccount_IsNotFound_AndOfAnArchivedOne_IsArchived()
    {
        Settings();
        var id = Guid.CreateVersion7();
        await Send(new CreateAccount(id, "Wallet", Currency.Pln, AccountKind.Cash));
        await Send(new ArchiveAccount(id));
        var version = accounts.Version;

        (await Send(new SetAccountPurpose(Guid.CreateVersion7(), AccountPurpose.Spending))).ShouldFailWith(AccountsErrorCodes.AccountNotFound, ErrorKind.NotFound);
        (await Send(new SetAccountPurpose(id, AccountPurpose.Spending))).ShouldFailWith(AccountsErrorCodes.AccountArchived, ErrorKind.BusinessRule);
        (await Send(new SetAccountPurpose(id, AccountPurpose.Savings))).ShouldFailWith(AccountsErrorCodes.AccountArchived, ErrorKind.BusinessRule);
        accounts.Version.ShouldBe(version);
    }

    [Fact]
    public async Task SetPurpose_ReadsTheStateThenCommitsUnderTheVersionRead()
    {
        ledger.Version = 7;
        store.Accounts.Add(StoredAccounts.Of(Guid.CreateVersion7(), "Wallet", Currency.Pln));

        var result = await new SetAccountPurposeHandler(new AccountsStateLoader(ledger, store), ledger)
            .Handle(new SetAccountPurpose(store.Accounts[0].Id, AccountPurpose.Spending), Cancellation);

        result.IsSuccess.ShouldBeTrue();
        log.Calls.ShouldBe(["version", "accounts", "journal", "version", "commit"]);
        var commit = ledger.Commits.ShouldHaveSingleItem();
        commit.ExpectedVersion.ShouldBe(7);
        commit.Saves.ShouldHaveSingleItem().ShouldBeOfType<DomainAccount>().Purpose.ShouldBe(DomainPurpose.Spending);
    }

    [Fact]
    public async Task GetAccounts_ShowsThePurpose()
    {
        var spending = Guid.CreateVersion7(FakeClock.DefaultStart);
        var savings = Guid.CreateVersion7(FakeClock.DefaultStart.AddMilliseconds(1));
        await Send(new CreateAccount(spending, "Wallet", Currency.Pln, AccountKind.Cash, AccountPurpose.Spending));
        clock.Advance(TimeSpan.FromSeconds(1));
        await Send(new CreateAccount(savings, "Main bank", Currency.Pln, AccountKind.Bank));

        (await List(includeArchived: false))!.Select(account => account.Purpose).ShouldBe([AccountPurpose.Spending, AccountPurpose.Savings]);
    }

    [Fact]
    public async Task Archive_WithoutABalance_OrWithAZeroBalance_Succeeds()
    {
        Settings();
        var never = Guid.CreateVersion7();
        var emptied = Guid.CreateVersion7();
        await Send(new CreateAccount(never, "Wallet", Currency.Pln, AccountKind.Cash));
        await Send(new CreateAccount(emptied, "Main bank", Currency.Pln, AccountKind.Bank));
        await Record(emptied, 120m, Today.AddDays(-3));
        await Record(emptied, 0m, Today.AddDays(-1));

        (await Send(new ArchiveAccount(never))).IsSuccess.ShouldBeTrue();
        (await Send(new ArchiveAccount(emptied))).IsSuccess.ShouldBeTrue();

        accounts.Accounts.ShouldAllBe(account => account.Status == DomainStatus.Archived);
    }

    [Fact]
    public async Task Archive_WithANonZeroLatestBalance_IsRefused()
    {
        Settings();
        var id = Guid.CreateVersion7();
        await Send(new CreateAccount(id, "Main bank", Currency.Pln, AccountKind.Bank));
        await Record(id, 0m, Today.AddDays(-3));
        await Record(id, 0.01m, Today.AddDays(-2));
        var version = accounts.Version;

        (await Send(new ArchiveAccount(id))).ShouldFailWith(AccountsErrorCodes.AccountNotEmpty, ErrorKind.BusinessRule);
        accounts.Version.ShouldBe(version);
    }

    [Fact]
    public async Task Archive_GoesByTheLatestBalance_NotByTheLatestRecorded()
    {
        Settings();
        var id = Guid.CreateVersion7();
        await Send(new CreateAccount(id, "Main bank", Currency.Pln, AccountKind.Bank));
        await Record(id, 0m, Today.AddDays(-1));

        // Recorded later, but of an earlier day: the zero of yesterday stays the latest.
        await Record(id, 300m, Today.AddDays(-5));

        (await Send(new ArchiveAccount(id))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Archive_IsRefused_AfterReversingAZeroBalance_LeavesAnEarlierNonZeroOne()
    {
        Settings();
        var id = Guid.CreateVersion7();
        await Send(new CreateAccount(id, "Main bank", Currency.Pln, AccountKind.Bank));
        await Record(id, 250m, Today.AddDays(-4));
        var zero = await Record(id, 0m, Today.AddDays(-2));

        (await Send(new ReverseBalanceObservation(Guid.CreateVersion7(), zero, Today, null, []))).IsSuccess.ShouldBeTrue();

        (await Send(new ArchiveAccount(id))).ShouldFailWith(AccountsErrorCodes.AccountNotEmpty, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task Archive_GoesByTodayInTheOwnersTimeZone()
    {
        // 2026-01-15 23:30 UTC is already 2026-01-16 in Warsaw: a balance read on the 16th counts today.
        Settings();
        clock.Set(new DateTimeOffset(2026, 1, 15, 23, 30, 0, TimeSpan.Zero));
        var id = Guid.CreateVersion7();
        await Send(new CreateAccount(id, "Main bank", Currency.Pln, AccountKind.Bank));
        await Record(id, 0m, Today);
        await Record(id, 40m, Today.AddDays(1));

        (await Send(new ArchiveAccount(id))).ShouldFailWith(AccountsErrorCodes.AccountNotEmpty, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task Archive_OfAnArchivedAccount_WritesNothing_AndOfAnUnknownOne_IsNotFound()
    {
        Settings();
        var id = Guid.CreateVersion7();
        await Send(new CreateAccount(id, "Wallet", Currency.Pln, AccountKind.Cash));
        await Send(new ArchiveAccount(id));
        var version = accounts.Version;

        (await Send(new ArchiveAccount(id))).IsSuccess.ShouldBeTrue();
        accounts.Version.ShouldBe(version);
        (await Send(new ArchiveAccount(Guid.CreateVersion7()))).ShouldFailWith(AccountsErrorCodes.AccountNotFound, ErrorKind.NotFound);
    }

    [Fact]
    public async Task Archive_WithoutSettings_IsSettingsNotFound_BeforeTheAccountIsLookedFor()
    {
        var id = Guid.CreateVersion7();
        await Send(new CreateAccount(id, "Wallet", Currency.Pln, AccountKind.Cash));

        (await Send(new ArchiveAccount(id))).ShouldFailWith(AccountsErrorCodes.SettingsNotFound, ErrorKind.NotFound);
        (await Send(new ArchiveAccount(Guid.CreateVersion7()))).ShouldFailWith(AccountsErrorCodes.SettingsNotFound, ErrorKind.NotFound);
    }

    [Fact]
    public async Task Archive_ReadsTheStateThenAsksForToday_AndCommits()
    {
        var sender = new FakeOwnerSettingsSender(log);
        store.Accounts.Add(StoredAccounts.Of(Guid.CreateVersion7(), "Wallet", Currency.Pln));

        var result = await new ArchiveAccountHandler(new AccountsStateLoader(ledger, store), ledger, sender, clock)
            .Handle(new ArchiveAccount(store.Accounts[0].Id), Cancellation);

        result.IsSuccess.ShouldBeTrue();
        log.Calls.ShouldBe(["version", "accounts", "journal", "version", "settings", "commit"]);
    }

    [Fact]
    public async Task Unarchive_MakesTheAccountActive_AndOfAnActiveOne_WritesNothing()
    {
        Settings();
        var id = Guid.CreateVersion7();
        await Send(new CreateAccount(id, "Wallet", Currency.Pln, AccountKind.Cash));
        var version = accounts.Version;

        (await Send(new UnarchiveAccount(id))).IsSuccess.ShouldBeTrue();
        accounts.Version.ShouldBe(version);

        await Send(new ArchiveAccount(id));
        (await Send(new UnarchiveAccount(id))).IsSuccess.ShouldBeTrue();
        accounts.Accounts.ShouldHaveSingleItem().Status.ShouldBe(DomainStatus.Active);
    }

    [Fact]
    public async Task Unarchive_WhenTheNameIsTakenAgain_IsRefused_AndOfAnUnknownAccount_IsNotFound()
    {
        Settings();
        var id = Guid.CreateVersion7();
        await Send(new CreateAccount(id, "Wallet", Currency.Pln, AccountKind.Cash));
        await Send(new ArchiveAccount(id));
        await Send(new CreateAccount(Guid.CreateVersion7(), "wallet", Currency.Pln, AccountKind.Cash));

        (await Send(new UnarchiveAccount(id))).ShouldFailWith(AccountsErrorCodes.AccountNameTaken, ErrorKind.BusinessRule);
        (await Send(new UnarchiveAccount(Guid.CreateVersion7()))).ShouldFailWith(AccountsErrorCodes.AccountNotFound, ErrorKind.NotFound);
    }

    [Fact]
    public async Task GetAccounts_ListsActiveAccountsAsCreated_WithTheirLatestBalanceToday()
    {
        Settings();
        // Stored without a creation time (the in-memory store stamps none), so the IDs give the order: increasing times.
        var bank = Guid.CreateVersion7(FakeClock.DefaultStart);
        var wallet = Guid.CreateVersion7(FakeClock.DefaultStart.AddMilliseconds(1));
        var old = Guid.CreateVersion7(FakeClock.DefaultStart.AddMilliseconds(2));
        await Send(new CreateAccount(bank, "Main bank", Currency.Pln, AccountKind.Bank));
        clock.Advance(TimeSpan.FromSeconds(1));
        await Send(new CreateAccount(wallet, "Wallet", Currency.Eur, AccountKind.Cash));
        clock.Advance(TimeSpan.FromSeconds(1));
        await Send(new CreateAccount(old, "Old savings", Currency.Pln, AccountKind.Other));
        await Send(new ArchiveAccount(old));
        await Record(bank, 1200.5m, Today.AddDays(-3));
        await Record(bank, 900m, Today.AddDays(-1));

        var active = (await List(includeArchived: false))!;
        var all = (await List(includeArchived: true))!;

        active.Select(account => account.Id).ShouldBe([bank, wallet]);
        all.Select(account => account.Id).ShouldBe([bank, wallet, old]);
        active[0].ShouldBe(new AccountDto(bank, "Main bank", Currency.Pln, AccountKind.Bank, AccountStatus.Active, Money.From(900m, Currency.Pln), Today.AddDays(-1)));
        active[1].ShouldBe(new AccountDto(wallet, "Wallet", Currency.Eur, AccountKind.Cash, AccountStatus.Active, null, null));
        all[2].Status.ShouldBe(AccountStatus.Archived);
        all[2].Kind.ShouldBe(AccountKind.Other);
    }

    [Fact]
    public async Task GetAccounts_WithoutSettings_ListsTheAccountsWithoutBalances()
    {
        var id = Guid.CreateVersion7();
        await Send(new CreateAccount(id, "Wallet", Currency.Pln, AccountKind.Cash));

        (await List(includeArchived: false)).ShouldBe([new AccountDto(id, "Wallet", Currency.Pln, AccountKind.Cash, AccountStatus.Active, null, null)]);
    }

    [Fact]
    public async Task GetAccounts_PassesOnAnyOtherFailureOfTheSettings()
    {
        settings.Failure = AppError.Conflict(ErrorCodes.ConcurrencyConflict);

        (await List(includeArchived: false, expectSuccess: false)).ShouldBeNull();
    }

    [Fact]
    public async Task GetAccounts_PassesOnAFailureThatIsNotAnAppError()
    {
        store.Accounts.Add(StoredAccounts.Of(Guid.CreateVersion7(), "Wallet", Currency.Pln));
        var failing = new FakeOwnerSettingsSender { Failure = new Error("The settings could not be read.") };

        var result = await new GetAccountsHandler(new AccountsStateLoader(ledger, store), failing, clock).Handle(new GetAccounts(), Cancellation);

        result.IsFailed.ShouldBeTrue();
    }

    [Fact]
    public async Task GetAccounts_ListsTheOldestAccountFirst_WhateverItsIdSaysAboutTheOrder()
    {
        var older = Guid.CreateVersion7(FakeClock.DefaultStart.AddDays(2));
        var newer = Guid.CreateVersion7(FakeClock.DefaultStart);
        store.Accounts.Add(StoredAccounts.Of(newer, "Newer", Currency.Pln, createdAt: FakeClock.DefaultStart.AddDays(-1)));
        store.Accounts.Add(StoredAccounts.Of(older, "Older", Currency.Pln, createdAt: FakeClock.DefaultStart.AddDays(-5)));

        var result = await new GetAccountsHandler(new AccountsStateLoader(ledger, store), new FakeOwnerSettingsSender(), clock).Handle(new GetAccounts(), Cancellation);

        result.Value.Select(account => account.Id).ShouldBe([older, newer]);
    }

    [Fact]
    public async Task GetAccounts_ReadsTheStateLikeEveryQuery_ThenAsksForToday()
    {
        var result = await new GetAccountsHandler(new AccountsStateLoader(ledger, store), new FakeOwnerSettingsSender(log), clock).Handle(new GetAccounts(), Cancellation);

        result.Value.ShouldBeEmpty();
        log.Calls.ShouldBe(["version", "accounts", "journal", "version", "settings"]);
    }

    private void Settings() => settings.Settings = FakeOwnerSettingsSender.Warsaw;

    private async Task<Guid> Record(Guid account, decimal balance, DateOnly on)
    {
        var id = Guid.CreateVersion7();
        var currency = accounts.Accounts.Single(candidate => candidate.Id == account).Currency;
        (await Send(new RecordAccountBalances(null, on, null, [], [new AccountBalanceLine(id, account, Money.From(balance, currency))]))).IsSuccess.ShouldBeTrue();
        clock.Advance(TimeSpan.FromSeconds(1));
        return id;
    }

    private async Task<IReadOnlyList<AccountDto>?> List(bool includeArchived, bool expectSuccess = true)
    {
        var result = await new GetAccountsHandler(new AccountsStateLoader(accounts, accounts), settings, clock).Handle(new GetAccounts(includeArchived), Cancellation);
        if (!expectSuccess)
        {
            result.ShouldFailWith(ErrorCodes.ConcurrencyConflict, ErrorKind.Conflict);
            return null;
        }

        return result.Value;
    }

    private async Task<Result> Send(object command)
    {
        var loader = new AccountsStateLoader(accounts, accounts);
        var owner = new FakeOwnerContext();
        var writer = new AccountsJournalWriter(loader, accounts, owner, clock, settings);
        return command switch
        {
            CreateAccount create => await new CreateAccountHandler(loader, accounts, owner).Handle(create, Cancellation),
            RenameAccount rename => await new RenameAccountHandler(loader, accounts).Handle(rename, Cancellation),
            SetAccountPurpose purpose => await new SetAccountPurposeHandler(loader, accounts).Handle(purpose, Cancellation),
            ArchiveAccount archive => await new ArchiveAccountHandler(loader, accounts, settings, clock).Handle(archive, Cancellation),
            UnarchiveAccount unarchive => await new UnarchiveAccountHandler(loader, accounts).Handle(unarchive, Cancellation),
            RecordAccountBalances balances => await new RecordAccountBalancesHandler(writer).Handle(balances, Cancellation),
            ReverseBalanceObservation reverse => await new ReverseBalanceObservationHandler(writer).Handle(reverse, Cancellation),
            _ => throw new InvalidOperationException($"Unknown command {command.GetType().Name}."),
        };
    }
}
