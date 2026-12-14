// Copy of FinTrack.Budget.Application.Tests.Accounts.RecordAccountBalancesHandlerTests; step 17 deletes the Budget original.
using FinTrack.Accounts.Application.Accounts;
using FinTrack.Accounts.Application.Journal;
using FinTrack.Accounts.Application.Tests.Histories;
using FinTrack.Accounts.Contracts.V1;
using FinTrack.Accounts.Domain;
using FinTrack.Accounts.Domain.Journal;
using FinTrack.Shared.Kernel.Monetary;
using FinTrack.Shared.Kernel.Results;
using FinTrack.Tests.Common;
using FluentResults;

namespace FinTrack.Accounts.Application.Tests.Accounts;

/// <summary>
/// Recording accounts' balances (plan 2 C3, step 3, moved to Accounts in step 16) through <see cref="AccountsJournalWriter"/>: one
/// <c>BalanceObserved</c> per line in one commit, the failures in their order, repeats (invariant 13), reversals and archived accounts,
/// and the history's view of an observation.
/// </summary>
public class RecordAccountBalancesHandlerTests
{
    private static readonly DateOnly Today = new(2026, 1, 15);

    private readonly CallLog log = new();
    private readonly FakeLedger ledger;
    private readonly FakeAccountsStore store;
    private readonly InMemoryAccounts accounts = new();
    private readonly FakeOwnerSettingsSender settings = new() { Settings = null };
    private readonly FakeClock clock = new();

    public RecordAccountBalancesHandlerTests()
    {
        ledger = new FakeLedger(log);
        store = new FakeAccountsStore(log);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OneLine_WritesOneObservation_UnderTheVersionReadFirst()
    {
        ledger.Version = 3;
        var account = Guid.CreateVersion7();
        store.Accounts.Add(StoredAccounts.Of(account, "Main bank", Currency.Pln));
        var id = Guid.CreateVersion7();
        var writer = new AccountsJournalWriter(new AccountsStateLoader(ledger, store), ledger, new FakeOwnerContext(), clock, new FakeOwnerSettingsSender(log));

        var result = await new RecordAccountBalancesHandler(writer)
            .Handle(new RecordAccountBalances(null, Today.AddDays(-1), "Statement", ["bank"], [new AccountBalanceLine(id, account, Pln(1250.4m))]), Cancellation);

        result.IsSuccess.ShouldBeTrue();
        log.Calls.ShouldBe(["version", "accounts", "journal", "version", "settings", "commit"]);
        var commit = ledger.Commits.ShouldHaveSingleItem();
        commit.Ledger.ShouldBe(AccountsLedger.Name);
        commit.ExpectedVersion.ShouldBe(3);
        commit.Saves.ShouldBeEmpty();
        var observed = commit.Appends.ShouldHaveSingleItem().ShouldBeOfType<BalanceObserved>();
        (observed.Id, observed.AccountId.Value, observed.Balance, observed.OccurredOn, observed.Note, observed.GroupId, observed.RecordedAt)
            .ShouldBe((id, account, Pln(1250.40m), Today.AddDays(-1), "Statement", (Guid?)null, clock.UtcNow));
        observed.Tags.ShouldBe(["bank"]);
    }

    [Fact]
    public async Task SeveralLines_WriteOneObservationEach_InOrder_UnderTheGroup()
    {
        Settings();
        var bank = await Account("Main bank", Currency.Pln);
        var wallet = await Account("Wallet", Currency.Eur);
        var group = Guid.CreateVersion7();
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();

        (await Send(new RecordAccountBalances(group, Today, null, [], [new(first, wallet, Money.From(40m, Currency.Eur)), new(second, bank, Pln(0m))])))
            .IsSuccess.ShouldBeTrue();

        accounts.Journal.Select(entry => entry.Id).ShouldBe([first, second]);
        accounts.Journal.ShouldAllBe(entry => entry.GroupId == group && entry.OccurredOn == Today);
        accounts.Journal.OfType<BalanceObserved>().Select(observed => (observed.AccountId.Value, observed.Balance))
            .ShouldBe([(wallet, Money.From(40m, Currency.Eur)), (bank, Pln(0m))]);
    }

    [Fact]
    public async Task AnUnknownAccount_IsNotFound_AndNothingIsWritten()
    {
        Settings();
        var bank = await Account("Main bank", Currency.Pln);
        var version = accounts.Version;

        var result = await Send(new RecordAccountBalances(Guid.CreateVersion7(), Today, null, [],
            [new(Guid.CreateVersion7(), bank, Pln(1m)), new(Guid.CreateVersion7(), Guid.CreateVersion7(), Pln(1m))]));

        result.ShouldFailWith(AccountsErrorCodes.AccountNotFound, ErrorKind.NotFound);
        accounts.Version.ShouldBe(version);
    }

    [Fact]
    public async Task WithoutSettings_ItIsSettingsNotFound()
    {
        var bank = await Account("Main bank", Currency.Pln);

        (await Send(Line(bank, Pln(1m)))).ShouldFailWith(AccountsErrorCodes.SettingsNotFound, ErrorKind.NotFound);
    }

    [Fact]
    public async Task AnyOtherFailureOfTheSettings_IsPassedOn_AndNothingIsWritten()
    {
        var bank = await Account("Main bank", Currency.Pln);
        settings.Failure = AppError.Conflict(ErrorCodes.ConcurrencyConflict);
        var version = accounts.Version;

        (await Send(Line(bank, Pln(1m)))).ShouldFailWith(ErrorCodes.ConcurrencyConflict, ErrorKind.Conflict);
        accounts.Version.ShouldBe(version);
    }

    [Fact]
    public async Task AnArchivedAccount_TakesNoBalance()
    {
        Settings();
        var bank = await Account("Main bank", Currency.Pln);
        (await Send(new ArchiveAccount(bank))).IsSuccess.ShouldBeTrue();

        (await Send(Line(bank, Pln(0m)))).ShouldFailWith(AccountsErrorCodes.AccountArchived, ErrorKind.BusinessRule);
        accounts.Journal.ShouldBeEmpty();
    }

    [Fact]
    public async Task ABalanceInAnotherCurrency_IsRefused()
    {
        Settings();
        var bank = await Account("Main bank", Currency.Pln);

        (await Send(Line(bank, Money.From(10m, Currency.Eur)))).ShouldFailWith(AccountsErrorCodes.AccountCurrencyMismatch, ErrorKind.BusinessRule);
    }

    [Fact]
    public async Task ABalanceOfTomorrow_IsRefused_AndOneOfToday_IsNot()
    {
        Settings();
        var bank = await Account("Main bank", Currency.Pln);

        (await Send(Line(bank, Pln(10m), Today.AddDays(1)))).ShouldFailWith(AccountsErrorCodes.EntryDateInFuture, ErrorKind.BusinessRule);
        (await Send(Line(bank, Pln(10m), Today))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task AnArchivedAccount_IsReportedBeforeTheEntriesOwnRules_AndTheFirstFailingLineCounts()
    {
        Settings();
        var bank = await Account("Main bank", Currency.Pln);
        var wallet = await Account("Wallet", Currency.Pln);
        (await Send(new ArchiveAccount(wallet))).IsSuccess.ShouldBeTrue();

        var result = await Send(new RecordAccountBalances(Guid.CreateVersion7(), Today.AddDays(1), null, [],
            [new(Guid.CreateVersion7(), bank, Money.From(1m, Currency.Eur)), new(Guid.CreateVersion7(), wallet, Pln(0m))]));

        result.Errors.Select(error => ((AppError)error).Code).ShouldBe([AccountsErrorCodes.AccountArchived]);
    }

    [Fact]
    public async Task ARepeat_WithTheSameContent_WritesNothing_EvenAfterTheAccountWasArchived()
    {
        Settings();
        var bank = await Account("Main bank", Currency.Pln);
        var command = Line(bank, Pln(0m));
        (await Send(command)).IsSuccess.ShouldBeTrue();
        (await Send(new ArchiveAccount(bank))).IsSuccess.ShouldBeTrue();
        var version = accounts.Version;

        (await Send(command)).IsSuccess.ShouldBeTrue();

        accounts.Version.ShouldBe(version);
        accounts.Journal.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task ARepeat_WithOtherContent_IsIdReused()
    {
        Settings();
        var bank = await Account("Main bank", Currency.Pln);
        var command = Line(bank, Pln(10m));
        await Send(command);

        (await Send(command with { Lines = [command.Lines[0] with { Balance = Pln(11m) }] }))
            .ShouldFailWith(AccountsErrorCodes.EntryIdReused, ErrorKind.Conflict);
        (await Send(command with { OccurredOn = Today.AddDays(-1) })).ShouldFailWith(AccountsErrorCodes.EntryIdReused, ErrorKind.Conflict);
    }

    [Fact]
    public async Task AnObservation_CanBeReversed_AndThenCountsAsNeverRecorded()
    {
        Settings();
        var bank = await Account("Main bank", Currency.Pln);
        await Record(bank, 300m, Today.AddDays(-3));
        var later = await Record(bank, 200m, Today.AddDays(-1));

        (await Reverse(later)).IsSuccess.ShouldBeTrue();

        var listed = (await new GetAccountsHandler(new AccountsStateLoader(accounts, accounts), settings, clock).Handle(new GetAccounts(), Cancellation)).Value;
        listed.ShouldHaveSingleItem().LatestBalance.ShouldBe(Pln(300m));
        listed[0].LatestBalanceOn.ShouldBe(Today.AddDays(-3));
    }

    [Fact]
    public async Task AnObservationOfAnArchivedAccount_CannotBeReversed()
    {
        Settings();
        var bank = await Account("Main bank", Currency.Pln);
        var zero = await Record(bank, 0m);
        (await Send(new ArchiveAccount(bank))).IsSuccess.ShouldBeTrue();

        (await Reverse(zero)).ShouldFailWith(AccountsErrorCodes.AccountArchived, ErrorKind.BusinessRule);

        // Unarchived again, it can.
        (await Send(new UnarchiveAccount(bank))).IsSuccess.ShouldBeTrue();
        (await Reverse(zero)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task TheHistory_ShowsTheBalance_AndTheReversalThatUndidIt()
    {
        Settings();
        var bank = await Account("Main bank", Currency.Pln);
        var observed = await Record(bank, 0m);
        var reversal = Guid.CreateVersion7();
        (await Send(new ReverseBalanceObservation(reversal, observed, Today, null, []))).IsSuccess.ShouldBeTrue();

        var history = (await new GetAccountBalanceHistoryHandler(new AccountsStateLoader(accounts, accounts)).Handle(new GetAccountBalanceHistory(bank), Cancellation)).Value;

        var dto = history.ShouldHaveSingleItem();
        (dto.Id, dto.Balance, dto.ObservedOn, dto.ReversedBy).ShouldBe((observed, Pln(0m), Today, (Guid?)reversal));
    }

    private void Settings() => settings.Settings = FakeOwnerSettingsSender.Warsaw;

    private async Task<Guid> Account(string name, Currency currency)
    {
        var id = Guid.CreateVersion7();
        (await Send(new CreateAccount(id, name, currency, AccountKind.Bank))).IsSuccess.ShouldBeTrue();
        return id;
    }

    private async Task<Guid> Record(Guid account, decimal balance, DateOnly? on = null)
    {
        var command = Line(account, Pln(balance), on);
        (await Send(command)).IsSuccess.ShouldBeTrue();
        clock.Advance(TimeSpan.FromSeconds(1));
        return command.Lines[0].Id;
    }

    private Task<Result> Reverse(Guid entry) => Send(new ReverseBalanceObservation(Guid.CreateVersion7(), entry, Today, null, []));

    private static RecordAccountBalances Line(Guid account, Money balance, DateOnly? on = null) =>
        new(null, on ?? Today, null, [], [new AccountBalanceLine(Guid.CreateVersion7(), account, balance)]);

    private static Money Pln(decimal amount) => Money.From(amount, Currency.Pln);

    private async Task<Result> Send(object command)
    {
        var loader = new AccountsStateLoader(accounts, accounts);
        var owner = new FakeOwnerContext();
        var writer = new AccountsJournalWriter(loader, accounts, owner, clock, settings);
        return command switch
        {
            CreateAccount create => await new CreateAccountHandler(loader, accounts, owner).Handle(create, Cancellation),
            ArchiveAccount archive => await new ArchiveAccountHandler(loader, accounts, settings, clock).Handle(archive, Cancellation),
            UnarchiveAccount unarchive => await new UnarchiveAccountHandler(loader, accounts).Handle(unarchive, Cancellation),
            RecordAccountBalances balances => await new RecordAccountBalancesHandler(writer).Handle(balances, Cancellation),
            ReverseBalanceObservation reverse => await new ReverseBalanceObservationHandler(writer).Handle(reverse, Cancellation),
            _ => throw new InvalidOperationException($"Unknown command {command.GetType().Name}."),
        };
    }
}
